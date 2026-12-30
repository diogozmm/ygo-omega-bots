using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy;

// Public card effects, independent of any inferred opponent deck or profile.
internal static class AngelechyInteraction
{
    private const int Cielo = 73090586;
    private static bool Live(DynamicCard c) => c.IsFaceup() && !c.IsDisabled() &&
        (c.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0;

    internal static bool ReplacesSearch(DynamicCard c) =>
        Live(c) && c.IsCode(Cielo) && c.CurrentCoordinates.Sequence is 5 or 6;

    internal static bool Unaffected(DynamicCard c) =>
        ReplacesSearch(c) || Live(c) && c.IsCode(54701958); // Liger Dancer
}

// One failed monster banish is not proof of general immunity. Suppress only
// another such attempt, until the next turn or a visible change to the target.
internal sealed class BanishAttempts
{
    private readonly record struct Target(int Id, CardCoordinate Slot, byte Position, bool Disabled, int Materials)
    {
        public static Target Of(DynamicCard c) =>
            new(c.ID, c.CurrentCoordinates, c.Position, c.IsDisabled(), c.Overlays?.Length ?? 0);
    }

    private Target? _pending;
    private readonly HashSet<Target> _failed = new();
    internal bool Avoid(DynamicCard c) => _failed.Count > 0 && _failed.Contains(Target.Of(c));
    internal void Aim(DynamicCard c)
    {
        if (c.ID > 0 && c.IsFaceup()) _pending = Target.Of(c);
    }

    internal int Observe(IEnumerable<DynamicCard> field, bool idle, bool interrupted, bool newTurn)
    {
        if (newTurn) { _failed.Clear(); _pending = null; }
        if (_failed.Count == 0 && _pending == null) return 0;
        bool Present(Target target) => field.Any(c => c.IsFaceup() && Target.Of(c) == target);
        _failed.RemoveWhere(t => !Present(t));
        if (_pending is not { } pending) return 0;
        if (interrupted || !Present(pending)) { _pending = null; return 0; }
        if (!idle) return 0;
        _pending = null;
        _failed.Add(pending);
        return pending.Id;
    }
}
