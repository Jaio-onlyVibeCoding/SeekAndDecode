using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.Core.Tests.Renaming;

public class RenameHistoryTests
{
    [Fact]
    public void Steps_come_back_newest_first()
    {
        var history = new RenameHistory();
        history.Push([("a", "b")]);
        history.Push([("b", "c"), ("x", "y")]);

        Assert.Equal(2, history.Count);
        Assert.Equal([("b", "c"), ("x", "y")], history.Latest);
        Assert.Equal([("b", "c"), ("x", "y")], history.Pop());
        Assert.Equal([("a", "b")], history.Pop());
        Assert.False(history.CanUndo);
        Assert.Empty(history.Pop());
        Assert.Empty(history.Latest);
    }

    [Fact]
    public void A_rename_that_changed_nothing_keeps_the_earlier_steps_reachable()
    {
        var history = new RenameHistory();
        history.Push([("a", "b")]);

        history.Push([]);

        Assert.Equal(1, history.Count);
        Assert.Equal([("a", "b")], history.Latest);
    }

    [Fact]
    public void Past_the_limit_the_oldest_step_goes()
    {
        var history = new RenameHistory();
        for (var i = 0; i < RenameHistory.MaxSteps + 5; i++)
        {
            history.Push([($"old{i}", $"new{i}")]);
        }

        Assert.Equal(RenameHistory.MaxSteps, history.Count);
        for (var i = 0; i < RenameHistory.MaxSteps - 1; i++)
        {
            history.Pop();
        }

        Assert.Equal([("old5", "new5")], history.Pop());
    }
}
