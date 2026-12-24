namespace AAEmu.Game.Models.Account;

/// <summary>
/// New values of one account for the database, null for what is not known and stays as it is
/// </summary>
public record AccountChange(uint AccountId, short? Labor, DateTime? LastLaborTick, uint? DivineClockTime, uint? DivineClockTaken);

/// <summary>
/// The account values that change all the time. They are kept in memory and written to the database together every now
/// and then, a trip to the database for every single change kept it busy with hundreds of them per second.
/// </summary>
public class PendingAccountValues
{
    private sealed class Entry
    {
        public short? Labor { get; set; }
        public DateTime? LastLaborTick { get; set; }
        public uint? DivineClockTime { get; set; }
        public uint? DivineClockTaken { get; set; }
        public bool Changed { get; set; }
    }

    private readonly object _lock = new();
    private readonly Dictionary<uint, Entry> _accounts = [];

    public void SetLabor(uint accountId, short labor)
    {
        lock (_lock)
        {
            var entry = EntryOf(accountId);
            entry.Labor = labor;
            entry.Changed = true;
        }
    }

    public void SetLastLaborTick(uint accountId, DateTime time)
    {
        lock (_lock)
        {
            var entry = EntryOf(accountId);
            entry.LastLaborTick = time;
            entry.Changed = true;
        }
    }

    public void SetDivineClock(uint accountId, uint timeElapsed, uint timesTaken)
    {
        lock (_lock)
        {
            var entry = EntryOf(accountId);
            entry.DivineClockTime = timeElapsed;
            entry.DivineClockTaken = timesTaken;
            entry.Changed = true;
        }
    }

    /// <summary>
    /// Remembers what the database says about the divine clock, a value set meanwhile is newer and stays
    /// </summary>
    /// <returns>The value that counts</returns>
    public (uint TimeElapsed, uint TimesTaken) RememberDivineClock(uint accountId, uint timeElapsed, uint timesTaken)
    {
        lock (_lock)
        {
            var entry = EntryOf(accountId);
            entry.DivineClockTime ??= timeElapsed;
            entry.DivineClockTaken ??= timesTaken;
            return (entry.DivineClockTime.Value, entry.DivineClockTaken.Value);
        }
    }

    /// <summary>
    /// The divine clock of an account, null when only the database knows it
    /// </summary>
    public (uint TimeElapsed, uint TimesTaken)? DivineClock(uint accountId)
    {
        lock (_lock)
        {
            return _accounts.TryGetValue(accountId, out var entry) && entry is { DivineClockTime: { } time, DivineClockTaken: { } taken }
                ? (time, taken)
                : null;
        }
    }

    /// <summary>
    /// Puts the values the database may not have yet over what was read from it
    /// </summary>
    public void ApplyTo(uint accountId, ref AccountDetails details)
    {
        lock (_lock)
        {
            if (!_accounts.TryGetValue(accountId, out var entry))
                return;

            details.Labor = entry.Labor ?? details.Labor;
            details.LastLaborTick = entry.LastLaborTick ?? details.LastLaborTick;
        }
    }

    /// <summary>
    /// Everything that changed since the last call. The values stay known here, so nobody reads an old one while they are written.
    /// </summary>
    public List<AccountChange> TakeChanges()
    {
        lock (_lock)
        {
            var changes = new List<AccountChange>();
            foreach (var (accountId, entry) in _accounts)
            {
                if (!entry.Changed)
                    continue;

                entry.Changed = false;
                changes.Add(new AccountChange(accountId, entry.Labor, entry.LastLaborTick, entry.DivineClockTime, entry.DivineClockTaken));
            }

            return changes;
        }
    }

    /// <summary>
    /// Has changes written the next time after all, for when the database did not take them
    /// </summary>
    public void PutBack(IEnumerable<AccountChange> changes)
    {
        lock (_lock)
        {
            foreach (var change in changes)
            {
                if (_accounts.TryGetValue(change.AccountId, out var entry))
                    entry.Changed = true;
            }
        }
    }

    /// <summary>
    /// Forgets the written values of accounts that are not in use, from then on the database is asked again
    /// </summary>
    public void ForgetUnused(Func<uint, bool> isInUse)
    {
        lock (_lock)
        {
            foreach (var accountId in _accounts.Where(entry => !entry.Value.Changed && !isInUse(entry.Key)).Select(entry => entry.Key).ToList())
                _accounts.Remove(accountId);
        }
    }

    private Entry EntryOf(uint accountId)
    {
        if (!_accounts.TryGetValue(accountId, out var entry))
        {
            entry = new Entry();
            _accounts.Add(accountId, entry);
        }

        return entry;
    }
}
