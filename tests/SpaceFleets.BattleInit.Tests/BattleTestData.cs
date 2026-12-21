using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.BattleInit.Tests;

internal sealed class BattleClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class TestSink(Action<BattleTermination> submit) : IBattleTerminationSink
{
    public void Submit(BattleTermination termination) => submit(termination);
}

internal static class BattleTestData
{
    internal static async Task<T[]> StartTogether<TInput, T>(TInput[] inputs, Func<TInput, T> action)
    {
        using var start = new Barrier(inputs.Length);
        // Dedicated workers keep the barrier independent of thread pool availability.
        var workers = inputs.Select(input => Task.Factory.StartNew(() =>
        {
            if (!start.SignalAndWait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Not all delivery workers reached the start barrier.");

            return action(input);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        return await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(20));
    }

    internal static BattleCreated CreateBattle() =>
        new(new BattleId(Guid.NewGuid()), new GroupId(Guid.NewGuid()), DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddSeconds(30), [Participant(), Participant()], Profile("100"));

    internal static BattleParticipant Participant() =>
        new(new PlayerId(Guid.NewGuid()), new ApplicationId(Guid.NewGuid()), new FleetId(Guid.NewGuid()),
            new BotRef("bot", "v1"));

    internal static RuleProfile Profile(string fuel) =>
        new(new RuleProfileKey("basic", 1), 2, 1200,
            [new RuleDefinition("fuel", 1, [new RuleParameter("capacity", fuel, "units")])]);
}
