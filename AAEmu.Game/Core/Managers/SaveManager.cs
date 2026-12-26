using System.Diagnostics;

using AAEmu.Commons.Utils;
using AAEmu.Commons.Utils.DB;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Tasks;
using AAEmu.Game.Models.Tasks.SaveTask;

using NLog;

namespace AAEmu.Game.Core.Managers;

public class SaveManager(
    ITaskManager taskManager,
    IHousingManager housingManager,
    IMailManager mailManager,
    IItemManager itemManager,
    IAuctionManager auctionManager,
    ICrimeManager crimeManager,
    IWorldManager worldManager) : Singleton<SaveManager>, ISaveManager
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private double Delay = 1;
    private bool _enabled = false;
    private bool _isSaving = false;
    private readonly object _lock = new();
    private SaveTickStartTask saveTask;
    public ShutdownTask ShutdownTask { get; set; } = null;

    public void Initialize()
    {
        Logger.Info("Initialising Save Manager...");
        _enabled = true;
        Delay = AppConfiguration.Instance.World.AutoSaveInterval;
        SaveTickStart();
    }

    public async System.Threading.Tasks.Task StopAsync()
    {
        _enabled = false;
        if (saveTask == null)
        {
            return;
        }
        var result = await saveTask.CancelAsync();
        if (result)
        {
            saveTask = null;
        }
        // Do one final save here
        DoSave();
    }

    public void SaveTickStart()
    {
        // Logger.Warn("SaveTickStart: Started");
        saveTask = new SaveTickStartTask();
        taskManager.Schedule(saveTask, TimeSpan.FromMinutes(Delay), TimeSpan.FromMinutes(Delay));
    }

    public bool DoSave()
    {
        if (_isSaving)
            return false;
        var saved = false;
        lock (_lock)
        {
            _isSaving = true;
            var stopWatch = new Stopwatch();
            stopWatch.Start();
            var parts = new List<(string Name, double Ms)>();
            var written = 0;

            void EndPart(string name)
            {
                parts.Add((name, stopWatch.Elapsed.TotalMilliseconds - parts.Sum(part => part.Ms)));
            }

            try
            {
                // Save stuff
                Logger.Debug("Saving DB ...");
                using (var connection = MySQL.CreateConnection())
                {
                    using (var transaction = connection.BeginTransaction())
                    {
                        EndPart("connecting");

                        // Houses
                        var savedHouses = housingManager.Save(connection, transaction);
                        EndPart("houses");
                        // Mail
                        var savedMails = mailManager.Save(connection, transaction);
                        EndPart("mails");
                        // Items
                        var saveItems = itemManager.Save(connection, transaction);
                        EndPart("items");
                        // Auction House
                        var savedAuctionHouse = auctionManager.Save(connection, transaction);
                        EndPart("auctions");
                        // Crimes
                        var savedCrimes = crimeManager.Save(connection, transaction);
                        EndPart("crimes");

                        // Characters
                        var savedCharacters = 0;
                        foreach (var c in worldManager.GetAllCharacters())
                        {
                            if (c.Save(connection, transaction))
                                savedCharacters++;
                            else
                                Logger.Error($"Failed to get save data for character {c.Id} - {c.Name}");
                        }

                        EndPart("characters");

                        // Slaves
                        var savedSlaves = 0;
                        foreach (var worldInstance in worldManager.GetWorlds())
                        {
                            foreach (var slave in worldInstance.GetAllSlaves())
                            {
                                if (slave.Save(connection, transaction))
                                    savedSlaves++;
                            }
                        }

                        EndPart("vehicles");

                        var totalCommits = 0;
                        totalCommits += savedHouses.Item1 + savedHouses.Item2;
                        totalCommits += savedMails.Item1 + savedMails.Item2;
                        totalCommits += saveItems.Item1 + saveItems.Item2 + saveItems.Item3;
                        totalCommits += savedAuctionHouse.Item1 + savedAuctionHouse.Item2;
                        totalCommits += savedCrimes.Item1 + savedCrimes.Item2;
                        totalCommits += savedCharacters;
                        totalCommits += savedSlaves;
                        written = totalCommits;

                        if (totalCommits <= 0)
                        {
                            Logger.Debug("No data to update ...");
                            saved = true;
                        }
                        else
                        {
                            try
                            {
                                transaction.Commit();
                                EndPart("commit");

                                if (savedHouses.Item1 + savedHouses.Item2 > 0)
                                    Logger.Debug($"Updated {savedHouses.Item1} and deleted {savedHouses.Item2} houses ...");
                                if (savedMails.Item1 + savedMails.Item2 > 0)
                                    Logger.Debug($"Updated {savedMails.Item1} and deleted {savedMails.Item2} mails ...");
                                if (saveItems.Item1 + saveItems.Item2 > 0)
                                    Logger.Debug($"Updated {saveItems.Item1} and deleted {saveItems.Item2} items in {saveItems.Item3} containers ...");
                                if (saveItems.Item3 > 0)
                                    Logger.Debug($"Updated {saveItems.Item3} item containers ...");
                                if (savedAuctionHouse.Item1 + savedAuctionHouse.Item2 > 0)
                                    Logger.Debug($"Updated {savedAuctionHouse.Item1} and deleted {savedAuctionHouse.Item2} auction items ...");
                                if (savedCrimes.Item1 + savedCrimes.Item2 > 0)
                                    Logger.Debug($"Updated {savedCrimes.Item1} and deleted {savedCrimes.Item2} crime events ...");
                                if (savedCharacters > 0)
                                    Logger.Debug($"Updated {savedCharacters} characters ...");
                                if (savedSlaves > 0)
                                    Logger.Debug($"Updated {savedSlaves} slaves ...");

                                saved = true;
                            }
                            catch (Exception e)
                            {
                                Logger.Error(e);
                                try
                                {
                                    transaction.Rollback();
                                }
                                catch (Exception eRollback)
                                {
                                    Logger.Error(eRollback);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, "DoSave Exception\n");
            }
            stopWatch.Stop();
            Logger.Info(Describe(stopWatch.Elapsed, written, parts));
        }
        _isSaving = false;
        return saved;
    }

    /// <summary>
    /// The line for the log, with the slowest parts first
    /// </summary>
    public static string Describe(TimeSpan took, int written, IEnumerable<(string Name, double Ms)> parts)
    {
        var slowest = parts.Where(part => part.Ms >= 1).OrderByDescending(part => part.Ms).Take(4)
            .Select(part => FormattableString.Invariant($"{part.Name} {part.Ms:F0} ms")).ToList();
        return FormattableString.Invariant($"Saving {written} changes took {took.TotalMilliseconds:F0} ms")
               + (slowest.Count == 0 ? "" : $", {string.Join(", ", slowest)}");
    }

    public void SaveTick()
    {
        if (!_enabled)
        {
            Logger.Warn("Auto-Saving disabled, skipping ...");
            return;
        }
        DoSave();
    }

    public void SetAutoSaveInterval()
    {
        Delay = AppConfiguration.Instance.World.AutoSaveInterval;
    }
}
