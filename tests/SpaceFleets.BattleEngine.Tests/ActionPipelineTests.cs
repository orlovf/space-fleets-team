using System;
using System.Collections.Generic;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class ActionPipelineTests
{
    private sealed class Step(List<string> trace, string name, bool allow = true) : ICommand
    {
        public bool Execute()
        {
            trace.Add(name);
            return allow;
        }
    }

    [Fact]
    public void EmptyPipelineReturnsOriginalCommandAndReplacementTakesItsPlace()
    {
        var trace = new List<string>();
        var original = new Step(trace, "base");
        Assert.Same(original, new ActionPipeline<List<string>>().Compose(trace, () => original));
        var pipeline = new ActionPipeline<List<string>>(
            new ActionPart<List<string>>("alternate", 0, t => new Step(t, "replacement"), ReplacesBase: true));
        Assert.True(pipeline.Compose(trace, () => throw new InvalidOperationException()).Execute());
        Assert.Equal(new[] { "replacement" }, trace);
    }

    [Fact]
    public void PhasesUsePriorityThenOrdinalRuleIdAndExecuteBaseOnce()
    {
        var pipeline = new ActionPipeline<List<string>>(
            new("a", 0, t => new Step(t, "a")),
            new("z", -1, t => new Step(t, "first")),
            new("Z", 0, t => new Step(t, "Z")),
            new("y", -2, t => new Step(t, "second debit"), "right"),
            new("x", -2, t => new Step(t, "first debit"), "left"));
        var trace = new List<string>();
        var created = 0;
        var command = pipeline.Compose(trace, () =>
        {
            created++;
            return new Step(trace, "base");
        });

        Assert.True(command.Execute());
        Assert.Equal(1, created);
        Assert.Equal(new[] { "first", "Z", "a", "base", "first debit", "second debit" }, trace);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "resource")]
    public void ConflictsFailBeforeCreatingAnyCommand(bool replace, string? resource)
    {
        static ICommand Create(int _) => throw new NotSupportedException();
        Assert.Throws<InvalidOperationException>(() => new ActionPipeline<int>(
            new("left", 0, Create, resource, replace), new("right", 1, Create, resource, replace)));
    }

    [Fact]
    public void LateRefusalStopsRemainingDebits()
    {
        var trace = new List<string>();
        var pipeline = new ActionPipeline<List<string>>(
            new("a", 0, t => new Step(t, "deny", false), "left"),
            new("b", 0, t => new Step(t, "skip"), "right"));
        Assert.False(pipeline.Compose(trace, () => new Step(trace, "base")).Execute());
        Assert.Equal(new[] { "base", "deny" }, trace);
    }

    [Fact]
    public void CheckExceptionPropagatesWithoutExecutingBase()
    {
        var trace = new List<string>();
        var pipeline = new ActionPipeline<List<string>>(
            new ActionPart<List<string>>("guard", 0, _ => new BrokenCheck()));
        var command = pipeline.Compose(trace, () => new Step(trace, "base"));
        Assert.Throws<ApplicationException>(() => command.Execute());
        Assert.Empty(trace);
    }

    private sealed class BrokenCheck : ICommand
    {
        public bool Execute() => throw new ApplicationException();
    }
}
