using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Brains;

// Public observations only. A detached material is a cost, not the activating card.
internal sealed class ChainEvidence
{
    private Dictionary<(int, int, int), DynamicCard> previous = new();
    private static (int, int, int) Slot(DynamicCard c) => (c.ID, c.CurrentCoordinates.Location, c.CurrentCoordinates.Sequence);
    internal DynamicCard Source { get; private set; }
    // A new body is only a hypothesis. It must never drive a targeted response.
    internal DynamicCard PossibleMonster { get; private set; }
    internal int Window { get; private set; }
    private DynamicCard pendingSummon;
    private bool open;
    private readonly List<(int, int, int)> links = new();
    internal bool Fresh { get; private set; }
    private readonly Dictionary<int, int> Detached = new();
    internal void EndWindow() => Detached.Clear();
    internal bool ConsumeMaterial(int id)
    {
        if (Detached.GetValueOrDefault(id) <= 0) return false;
        Detached[id]--;
        return true;
    }
    private HashSet<int> setZones = new();
    internal void Clear() { setZones.Clear(); ClearEvidence(); }
    private void ClearEvidence() { previous.Clear(); links.Clear(); Detached.Clear(); pendingSummon = Source = PossibleMonster = default; Fresh = open = false; Window = 0; }

    private static IEnumerable<CardCoordinate> OwnTargets(DynamicCard c) =>
        c.ChainOnlyOwnTargets ?? Array.Empty<CardCoordinate>();

    private static IEnumerable<CardCoordinate> Targets(DynamicCard c) =>
        (c.ChainOnlyOwnTargets ?? Array.Empty<CardCoordinate>()).Concat(c.CurrentChainTargets ?? Array.Empty<CardCoordinate>());

    internal void Observe(InterruptionObservation obs)
    {
        // Only remember the occupied zones, never the identity of a set card.
        var wasSet = setZones;
        setZones = obs.OppSpells.Where(c => c.IsFacedown()).Select(c => (int)c.CurrentCoordinates.Sequence).ToHashSet();
        // Preserve public occupancy across the turn boundary, without carrying over a chain.
        var priorSlots = previous.Keys.ToHashSet();
        if (obs.NewTurn) ClearEvidence();
        var field = obs.OppMonsters.Concat(obs.OppSpells).Where(c => c.ID > 0 && c.IsFaceup()).ToList();
        var cards = field.Concat(obs.OppGrave).Concat(obs.OppBanished.Where(c => c.IsFaceup())).Where(c => c.ID > 0).ToList();
        var marked = cards.Where(c => c.HasStatus(Status.Chaining)).ToList();
        var added = marked.Where(c => !previous.TryGetValue(Slot(c), out var old) || !old.HasStatus(Status.Chaining)).ToList();
        var paid = new List<DynamicCard>();
        // Compare the whole board so moving an Xyz stack does not create a phantom cost.
        // GY updates may follow the monster-zone update in a later prompt.
        var remaining = field.SelectMany(c => c.Overlays ?? Array.Empty<int>()).ToList();
        foreach (var id in previous.Values.SelectMany(c => c.Overlays ?? Array.Empty<int>()))
            if (id > 0 && !remaining.Remove(id)) Detached[id] = Detached.GetValueOrDefault(id) + 1;
        foreach (var c in field)
        {
            if (!previous.TryGetValue(Slot(c), out var old) || old.Overlays == null ||
                old.Overlays.Length <= (c.Overlays?.Length ?? 0)) continue;
            paid.Add(c);
        }
        // Omega may also report the inverse relationship on the target. The outgoing
        // edge is stronger evidence than a generic change on both cards.
        var outgoing = cards.Where(c => OwnTargets(c).Any() &&
            (!previous.TryGetValue(Slot(c), out var old) || OwnTargets(c).Except(OwnTargets(old)).Any())).ToList();
        var targets = cards.Where(c => Targets(c).Any() &&
            (!previous.TryGetValue(Slot(c), out var old) || Targets(c).Except(Targets(old)).Any())).ToList();
        // Omega sometimes exposes only the incoming edge on one of our cards.
        var incoming = obs.OurField.SelectMany(c => c.CurrentChainTargets ?? Array.Empty<CardCoordinate>()).ToHashSet();
        var inverse = field.Where(c => incoming.Contains(c.CurrentCoordinates) &&
            (marked.Count == 0 || marked.Contains(c))).ToArray();
        var revealed = field.Where(c => !previous.ContainsKey(Slot(c))).ToList();
        var prior = Source;
        // A face-up hand trap paid to the GY can be the only visible link.
        var graveLinks = obs.OppGrave.Where(c => c.ID > 0 && (c.IsCode(91800273, 14558127, 14558128, 59438930, 94145021) ||
            Opponent.OpponentKnowledge.TryGet(c.ID, out var info) && info.Role == Opponent.ThreatRole.HandTrap) &&
            !previous.ContainsKey(Slot(c)) && !Detached.ContainsKey(c.ID) &&
            !previous.Values.Any(old => old.ID == c.ID)).ToList();
        // A newly summoned body is not proof of activation. A flipped spell/trap is stronger evidence.
        var flipped = revealed.Where(c => (c.CurrentCoordinates.Location & (int)CardLocation.SpellZone) != 0 &&
            !priorSlots.Contains(Slot(c)) && (wasSet.Contains(c.CurrentCoordinates.Sequence) ||
            c.HasStatus(Status.ActFromHand | Status.Chaining) || !Planning.ChainResolution.Persistent(c) ||
            !obs.NewTurn && priorSlots.Count > 0)).ToList();
        var turnedUp = flipped.Where(c => wasSet.Contains(c.CurrentCoordinates.Sequence)).ToArray();
        bool uniqueFlip = turnedUp.Length == 1 && !obs.AtIdle && added.Count == 0 && paid.Count == 0 &&
            (obs.OpponentChained || turnedUp[0].HasStatus(Status.ActFromHand | Status.Chaining) ||
             Targets(turnedUp[0]).Any());
        if (!open || obs.AtIdle || !obs.OpponentChained && marked.Count == 0) links.Clear();
        links.RemoveAll(key => !marked.Any(c => Slot(c) == key));
        if (added.Count > 1) links.Clear(); // simultaneous flags do not establish order
        var retained = links.Count > 0 && obs.OpponentChained && !obs.AtIdle
            ? marked.FirstOrDefault(c => Slot(c) == links[^1]) : default;
        bool directed = outgoing.Count == 1 && (added.Count == 0 || added.Contains(outgoing[0]));
        bool confirmedInverse = inverse.Length == 1 && obs.OpponentChained && !obs.AtIdle &&
            outgoing.Count == 0 && paid.Count == 0 && added.Count == 0 && graveLinks.Count == 0 &&
            (flipped.Count == 0 || flipped.Contains(inverse[0]));
        Fresh = confirmedInverse && (!open || Slot(inverse[0]) != Slot(prior)) || added.Count == 1 || paid.Count == 1 || directed || targets.Count == 1;
        Source = added.Count == 1 ? added[0] : paid.Count == 1 ? paid[0] : directed ? outgoing[0] :
            confirmedInverse ? inverse[0] :
            uniqueFlip ? turnedUp[0] :
            targets.Count == 1 && (added.Count == 0 || added.Contains(targets[0])) ? targets[0] :
            obs.OpponentChained && !obs.AtIdle && flipped.Count == 1 && added.Count == 0 ? flipped[0] :
            added.Count == 0 && obs.OpponentChained && !obs.AtIdle && !obs.NewTurn && graveLinks.Count == 1 ? graveLinks[0] :
            marked.Count == 1 ? marked[0] : retained.ID > 0 ? retained :
            open && obs.OpponentChained && !obs.AtIdle && revealed.Count == 0 && added.Count == 0 &&
            paid.Count == 0 && outgoing.Count == 0 && targets.Count == 0 && graveLinks.Count == 0
                ? field.FirstOrDefault(c => Slot(c) == Slot(prior) && (Targets(c).Any() ||
                    (c.CurrentCoordinates.Location & (int)CardLocation.SpellZone) != 0 && !Planning.ChainResolution.Persistent(c)))
                : default;
        if (obs.AtIdle) { Source = default; Fresh = false; }
        // A summon and its optional trigger can reach us in adjacent prompts.
        // Carry one candidate for just one unchanged prompt, never as a confirmed source.
        var recent = pendingSummon;
        pendingSummon = PossibleMonster = default;
        bool clean = Source.ID == 0 && !obs.AtIdle && !obs.NewTurn && marked.Count == 0 &&
            paid.Count == 0 && targets.Count == 0 && graveLinks.Count == 0;
        if (clean && revealed.Count == 1 && revealed[0].HasType(CardType.Monster) &&
            revealed[0].HasType(CardType.Effect) && !revealed[0].IsDisabled())
        {
            if (!obs.OpponentChained) pendingSummon = revealed[0];
            PossibleMonster = revealed[0];
        }
        else if (clean && obs.OpponentChained && revealed.Count == 0 && recent.ID > 0)
            PossibleMonster = field.FirstOrDefault(c => Slot(c) == Slot(recent) && !c.IsDisabled());
        if (Source.ID > 0 && marked.Any(c => Slot(c) == Slot(Source)))
        {
            links.Remove(Slot(Source));
            links.Add(Slot(Source));
        }
        if (Source.ID > 0 && (flipped.Contains(Source) || graveLinks.Contains(Source))) Fresh = true;
        bool current = !obs.AtIdle && (obs.OpponentChained || marked.Count > 0);
        if (current && (!open || Fresh && Slot(prior) != Slot(Source))) Window++;
        open = current;
        previous.Clear();
        foreach (var c in cards) previous[Slot(c)] = c;
    }
}
