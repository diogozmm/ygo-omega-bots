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
    internal int Window { get; private set; }
    private bool open;
    internal bool Fresh { get; private set; }
    private readonly Dictionary<int, int> Detached = new();
    internal void EndWindow() => Detached.Clear();
    internal bool ConsumeMaterial(int id)
    {
        if (Detached.GetValueOrDefault(id) <= 0) return false;
        Detached[id]--;
        return true;
    }
    internal void Clear() { previous.Clear(); Detached.Clear(); Source = default; Fresh = open = false; Window = 0; }

    internal void Observe(InterruptionObservation obs)
    {
        if (obs.NewTurn) Clear();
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
        var targets = field.Where(c => c.CurrentChainTargets?.Length > 0 &&
            (!previous.TryGetValue(Slot(c), out var old) || old.CurrentChainTargets?.Length is null or 0)).ToList();
        var revealed = field.Where(c => !previous.ContainsKey(Slot(c))).ToList();
        var prior = Source;
        Fresh = added.Count == 1 || paid.Count == 1 || targets.Count == 1;
        Source = added.Count == 1 ? added[0] : paid.Count == 1 ? paid[0] : targets.Count == 1 ? targets[0] :
            marked.Count == 1 ? marked[0] : marked.Count == 0 && obs.OpponentChained && !obs.AtIdle && revealed.Count == 1 ? revealed[0] :
            marked.Count == 0 && obs.OpponentChained && !obs.AtIdle && revealed.Count == 0 && field.Any(c => Slot(c) == Slot(prior)) ? prior : default;
        bool current = !obs.AtIdle && (obs.OpponentChained || marked.Count > 0);
        if (current && (!open || Fresh && Slot(prior) != Slot(Source))) Window++;
        open = current;
        previous.Clear();
        foreach (var c in cards) previous[Slot(c)] = c;
    }
}
