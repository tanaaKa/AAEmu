using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.World;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.World;

[NotInParallel]
public class WorldTemplateCellsTests
{
    private const int Cell = WorldManager.CELL_SIZE;
    private WorldConfig _previousWorldConfig;

    [Before(Test)]
    public void Setup()
    {
        _previousWorldConfig = AppConfiguration.Instance.World;
        AppConfiguration.Instance.World = new WorldConfig();
    }

    [After(Test)]
    public void Teardown()
    {
        AppConfiguration.Instance.World = _previousWorldConfig;
    }

    private static WorldTemplate Create(int columns, int rows)
    {
        var template = new WorldTemplate { Name = "test_cells", CellX = columns, CellY = rows, Cells = new WorldCell[columns, rows] };
        for (var x = 0; x < columns; x++)
            for (var y = 0; y < rows; y++)
                template.Cells[x, y] = new WorldCell(x, y, template);
        return template;
    }

    [Test]
    [Arguments(-1, 0)]
    [Arguments(0, -1)]
    [Arguments(2, 0)]
    [Arguments(0, 3)]
    public async Task GetCell_JustOutsideTheMap_ReturnsNull(int x, int y)
    {
        await Assert.That(Create(2, 3).GetCell(x, y)).IsNull();
    }

    [Test]
    [Arguments(-5, 10)]
    [Arguments(10, -5)]
    [Arguments(2 * Cell, 10)]
    [Arguments(10, 3 * Cell)]
    public async Task GetRawHeightMapHeight_OutsideTheMap_ReturnsZero(int x, int y)
    {
        await Assert.That(Create(2, 3).GetRawHeightMapHeight(x, y)).IsEqualTo(0f);
    }

    [Test]
    public async Task LoadAhead_NearACorner_LoadsTheCellsThatMeetThere()
    {
        var template = Create(4, 4);

        template.LoadAhead(new JVector(2 * Cell - 50f, 2 * Cell + 50f, 0f), 200f);

        for (var i = 0; i < 500 && CountLoaded(template) < 4; i++)
            await Task.Delay(10);
        await Assert.That(CountLoaded(template)).IsEqualTo(4);
        await Assert.That(template.Cells[1, 1].Loaded && template.Cells[1, 2].Loaded && template.Cells[2, 1].Loaded && template.Cells[2, 2].Loaded).IsTrue();
    }

    [Test]
    public async Task LoadAhead_OutsideTheMap_LoadsNothing()
    {
        var template = Create(2, 2);

        template.LoadAhead(new JVector(-5000f, 100f, 0f), 200f);
        template.LoadAhead(new JVector(9000f, 100f, 0f), 200f);

        await Task.Delay(50);
        await Assert.That(CountLoaded(template)).IsEqualTo(0);
    }

    [Test]
    public async Task LoadAhead_CellsAreStillLoading_IsNotReadyYet()
    {
        var template = Create(2, 2);
        var position = new JVector(100f, 100f, 0f);

        await Assert.That(template.LoadAhead(position, 50f)).IsFalse();

        var isReady = false;
        for (var i = 0; i < 500 && !isReady; i++)
        {
            await Task.Delay(10);
            isReady = template.LoadAhead(position, 50f);
        }

        await Assert.That(isReady).IsTrue();
    }

    private static int CountLoaded(WorldTemplate template) => template.Cells.Cast<WorldCell>().Count(cell => cell.Loaded);
}
