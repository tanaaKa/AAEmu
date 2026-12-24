using AAEmu.Game.Models.Account;

namespace AAEmu.UnitTests.Game.Models.Account;

public class PendingAccountValuesTests
{
    private static readonly DateTime s_time = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task TakeChanges_SeveralChangesOfOneAccount_BecomeOneWithTheNewestValues()
    {
        var pending = new PendingAccountValues();
        pending.SetLabor(7, 100);
        pending.SetLabor(7, 90);
        pending.SetLastLaborTick(7, s_time);
        pending.SetDivineClock(7, 60, 1);

        var changes = pending.TakeChanges();

        await Assert.That(changes).HasSingleItem();
        await Assert.That(changes[0]).IsEqualTo(new AccountChange(7, 90, s_time, 60, 1));
    }

    [Test]
    public async Task TakeChanges_ValuesNeverSet_StayUnknown()
    {
        var pending = new PendingAccountValues();
        pending.SetLabor(7, 100);

        await Assert.That(pending.TakeChanges()[0]).IsEqualTo(new AccountChange(7, 100, null, null, null));
    }

    [Test]
    public async Task TakeChanges_NothingNewSinceTheLastTime_IsEmpty()
    {
        var pending = new PendingAccountValues();
        pending.SetLabor(7, 100);
        pending.TakeChanges();

        await Assert.That(pending.TakeChanges()).IsEmpty();
    }

    [Test]
    public async Task PutBack_ValueChangedDuringTheFailedWrite_GivesTheNewestOne()
    {
        var pending = new PendingAccountValues();
        pending.SetLabor(7, 100);
        var failed = pending.TakeChanges();
        pending.SetLabor(7, 80);

        pending.PutBack(failed);

        await Assert.That(pending.TakeChanges()[0].Labor).IsEqualTo((short)80);
    }

    [Test]
    public async Task PutBack_NothingChangedSince_IsWrittenTheNextTime()
    {
        var pending = new PendingAccountValues();
        pending.SetDivineClock(7, 60, 1);
        var failed = pending.TakeChanges();

        pending.PutBack(failed);

        await Assert.That(pending.TakeChanges()).IsEquivalentTo(failed);
    }

    [Test]
    public async Task RememberDivineClock_SetWhileTheDatabaseWasAsked_KeepsTheNewerValue()
    {
        var pending = new PendingAccountValues();
        pending.SetDivineClock(7, 60, 1);

        var clock = pending.RememberDivineClock(7, 0, 0);

        await Assert.That(clock).IsEqualTo((60u, 1u));
    }

    [Test]
    public async Task RememberDivineClock_ReadFromTheDatabase_IsNotWrittenBack()
    {
        var pending = new PendingAccountValues();

        pending.RememberDivineClock(7, 60, 1);

        await Assert.That(pending.DivineClock(7)).IsEqualTo((60u, 1u));
        await Assert.That(pending.TakeChanges()).IsEmpty();
    }

    [Test]
    public async Task ApplyTo_LaborNotWrittenYet_GoesOverWhatTheDatabaseSays()
    {
        var pending = new PendingAccountValues();
        pending.SetLabor(7, 80);
        var details = new AccountDetails { Labor = 100, LastLaborTick = s_time };

        pending.ApplyTo(7, ref details);

        await Assert.That(details.Labor).IsEqualTo((short)80);
        await Assert.That(details.LastLaborTick).IsEqualTo(s_time);
    }

    [Test]
    public async Task ForgetUnused_AccountOffline_IsForgottenOnlyOnceItIsWritten()
    {
        var pending = new PendingAccountValues();
        pending.SetDivineClock(7, 60, 1);

        pending.ForgetUnused(_ => false);
        await Assert.That(pending.DivineClock(7)).IsEqualTo((60u, 1u));

        pending.TakeChanges();
        pending.ForgetUnused(_ => false);
        await Assert.That(pending.DivineClock(7)).IsNull();
    }

    [Test]
    public async Task ForgetUnused_AccountOnline_IsKept()
    {
        var pending = new PendingAccountValues();
        pending.RememberDivineClock(7, 60, 1);

        pending.ForgetUnused(accountId => accountId == 7);

        await Assert.That(pending.DivineClock(7)).IsEqualTo((60u, 1u));
    }
}
