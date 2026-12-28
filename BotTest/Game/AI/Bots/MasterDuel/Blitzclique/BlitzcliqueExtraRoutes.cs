using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique;

// Each summon consumes distinct bodies and one actual Extra Deck copy. Only the first
// move is committed. Omega revalidates every subsequent move after responses.
internal static class BlitzcliqueExtraRoutes
{
    internal const int Albaz = 68468459;
    internal readonly record struct Body(int Id, int Level, bool Tuner, bool Water, bool Dragon, bool Enemy = false)
    {
        internal static Body From(DynamicCard c, bool enemy = false)
        {
            var known = Of(c.ID);
            return new(c.ID, c.HasType(CardType.Xyz | CardType.Link) ? 0 : c.Level > 0 ? c.Level : known.Level,
                c.HasType(CardType.Tuner) || known.Tuner, c.HasAttribute(CardAttribute.Water) || known.Water,
                c.HasRace(CardRace.Dragon) || known.Dragon, enemy);
        }

        internal static Body Of(int id) => new(id, id switch
        {
            EmiBlitzclique => 1, GrainBlitzclique or AngelechyEnlisted => 2,
            GhostOgre or CrackleBlitzclique or VortexTrooper => 3,
            SurgeBlitzclique or Albaz => 4, Brionac or CoralDragon => 6, PrimaDonna => 7,
            Packbit or Kamra or WhiskerBlitzclique or AlbaLenatus => 8, ThunderKing or Archethys => 9,
            Gymir or Shatranga => 10, _ => 0
        }, id is GhostOgre or CoralDragon or PrimaDonna or AngelechyEnlisted,
            id is PrimaDonna or CoralDragon or Gymir or Brionac or Archethys or Packbit,
            id is CoralDragon or Albaz or AlbaLenatus);
    }

    internal sealed record Route(int[] Steps, int[] Materials, double Score)
    {
        internal string Line => string.Join(" → ", Steps.Select(i => "Extra: " + Names.GetValueOrDefault(i, i.ToString())));
    }

    internal static bool Legal(int id, IReadOnlyList<Body> group)
    {
        if (group.Count < 2) return false;
        if (id == AlbaLenatus)
            return group.Any(c => c.Id == Albaz) && group.All(c => c.Dragon && c.Id != AlbaLenatus);
        if (group.Any(c => c.Enemy || c.Level <= 0)) return false;
        if (id is Dingirsu or Drastrius or SilentArk)
            return group.Count == (id == Drastrius ? 3 : 2) && group.All(c => c.Level == (id == SilentArk ? 4 : 8));
        return BlitzcliqueBotBrain.ExtraBoss(id) && group.Count(c => c.Tuner) == 1 &&
            (id != Gymir || group.Any(c => c.Tuner && c.Water)) &&
            (id != AngelechyEnlisted || group.Count == 2) && group.Sum(c => c.Level) == Body.Of(id).Level;
    }

    internal static IReadOnlyDictionary<int, Route> Search(IEnumerable<Body> bodies, IEnumerable<int> extra,
        Func<int, double> value, IReadOnlySet<int>? offered = null, bool handOnly = false, int budget = 512, int[]? required = null)
    {
        var best = new Dictionary<int, Route>();
        if (handOnly) return best;
        var copies = extra.Where(BlitzcliqueBotBrain.ExtraBoss).ToList();
        var path = new List<int>();
        void Visit(Body[] field, int[] first, double cost, int[] needed)
        {
            if (field.Length < 2 || field.Length > 12 || budget <= 0) return;
            var seen = new HashSet<string>();
            for (int bits = 3; bits < 1 << field.Length; bits++)
            {
                if ((bits & (bits - 1)) == 0) continue;
                var group = field.Where((_, i) => (bits & (1 << i)) != 0).ToArray();
                int level = group.Sum(c => c.Level);
                foreach (int id in copies.Distinct().ToArray())
                {
                    if (path.Count == 0 && offered != null && !offered.Contains(id)) continue;
                    if (id is not (Dingirsu or Drastrius or SilentArk or AlbaLenatus) && Body.Of(id).Level != level) continue;
                    if (!Legal(id, group)) continue;
                    var next = field.Where((_, i) => (bits & (1 << i)) == 0).Append(Body.Of(id)).ToArray();
                    // Some material is used only on the second Synchro. Require every planned
                    // addition to contribute to the line, including duplicate copies.
                    var remaining = needed.ToList();
                    foreach (var body in group.Where(c => !c.Enemy)) remaining.Remove(body.Id);
                    if (!seen.Add(id + "/" + string.Join(",", next.Select(c => c.Id).Order()) + "/" + string.Join(",", remaining))) continue;
                    if (--budget < 0) return;
                    var materials = path.Count == 0 ? group.Select(c => c.Id).ToArray() : first;
                    path.Add(id);
                    double loss = cost + group.Sum(c => c.Enemy ? -4 : c.Id switch
                    {
                        WhiskerBlitzclique => 14, Gymir or Drastrius => 40, CoralDragon => -3, _ => 1
                    });
                    double score = value(id) - loss;
                    if (remaining.Count == 0 && score > 0 && (!best.TryGetValue(path[0], out var old) || old.Score < score))
                        best[path[0]] = new(path.ToArray(), materials, score);
                    copies.Remove(id);
                    if (copies.Count > 0 && next.Length >= 2)
                        Visit(next, materials, loss + 2, remaining.ToArray());
                    copies.Add(id);
                    path.RemoveAt(path.Count - 1);
                }
            }
        }
        Visit(bodies.ToArray(), Array.Empty<int>(), 0, required ?? Array.Empty<int>());
        return best;
    }
}
