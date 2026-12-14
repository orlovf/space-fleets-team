using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed partial class MatchmakingService
{
    private static readonly TimeSpan ConnectWindow = TimeSpan.FromSeconds(30);
    private readonly Func<Guid> newBattleEntityId;
    private readonly Dictionary<BattleId, BattleEntry> battles = new();

    public BattleCreated? GetBattle(BattleId id)
    {
        lock (state)
            return battles.GetValueOrDefault(id)?.Created;
    }

    public PlayerParticipation? GetParticipation(PlayerId playerId)
    {
        lock (state)
            return participation.GetValueOrDefault(playerId);
    }

    public ImmutableArray<BattleCreated> GetPendingBattles()
    {
        lock (state)
        {
            return battles.Values.Where(battle => !battle.Delivered && battle.EndReason is null)
                .Select(battle => battle.Created).ToImmutableArray();
        }
    }

    public BattleDeliveryResult DeliverBattle(BattleId id, IBattleInitializer initializer)
    {
        ArgumentNullException.ThrowIfNull(initializer);
        if (Monitor.IsEntered(state))
            throw new InvalidOperationException("Battle delivery must run outside a state transition.");

        BattleEntry battle;
        lock (state)
        {
            if (!battles.TryGetValue(id, out var found))
                return new BattleDeliveryResult(BattleDeliveryStatus.NotFound);

            battle = found;
            if (battle.Delivered || battle.EndReason is not null)
                return new BattleDeliveryResult(BattleDeliveryStatus.AlreadyDelivered);
            if (battle.Delivering)
                return new BattleDeliveryResult(BattleDeliveryStatus.InProgress);

            battle.Delivering = true;
        }

        try
        {
            if (initializer.Accept(battle.Created) != id)
                return new BattleDeliveryResult(BattleDeliveryStatus.Conflict);

            lock (state)
                battle.Delivered = true;

            return new BattleDeliveryResult(BattleDeliveryStatus.Delivered);
        }
        catch (Exception error)
        {
            return new BattleDeliveryResult(BattleDeliveryStatus.Failed, error);
        }
        finally
        {
            lock (state)
                battle.Delivering = false;
        }
    }

    public void Submit(BattleTermination termination) => Terminate(termination);

    public OperationStatus Terminate(BattleTermination termination) => Run(_ =>
    {
        ArgumentNullException.ThrowIfNull(termination);
        if (!Enum.IsDefined(termination.Reason))
            return OperationStatus.Invalid;
        if (!battles.TryGetValue(termination.BattleId, out var battle))
            return OperationStatus.NotFound;
        if (battle.EndReason is { } previous)
            return previous == termination.Reason ? OperationStatus.Duplicate : OperationStatus.Conflict;

        battle.EndReason = termination.Reason;
        var endedParticipation = new PlayerParticipation(null, termination.BattleId);
        // Remove the slot only if it still contains this battle.
        ICollection<KeyValuePair<PlayerId, PlayerParticipation>> slots = participation;
        foreach (var participant in battle.Created.Participants)
            slots.Remove(new KeyValuePair<PlayerId, PlayerParticipation>(participant.PlayerId, endedParticipation));

        return OperationStatus.Applied;
    });

    private void CreateBattle(GroupSnapshot group, ImmutableArray<PlayerId> confirmations, PlayerId confirmer)
    {
        var first = applications[group.FirstApplicationId];
        var second = applications[group.SecondApplicationId];
        var battleId = new BattleId(NextBattleEntityId());
        var firstFleet = new FleetId(NextBattleEntityId());
        var secondFleet = new FleetId(NextBattleEntityId());
        if (battles.ContainsKey(battleId) || firstFleet == secondFleet)
            throw new InvalidOperationException("The generated battle or fleet IDs conflict.");

        var createdAt = clock.GetUtcNow();
        var battle = new BattleCreated(battleId, group.GroupId, createdAt, createdAt + ConnectWindow,
            [
                new BattleParticipant(first.Snapshot.PlayerId, first.Snapshot.ApplicationId, firstFleet, first.Bot),
                new BattleParticipant(second.Snapshot.PlayerId, second.Snapshot.ApplicationId, secondFleet, second.Bot)
            ], group.SelectedProfile);

        battles.Add(battleId, new BattleEntry(battle));
        groups[group.GroupId] = group with { Confirmations = confirmations, Status = GroupStatus.BattleCreated, BattleId = battleId };
        Consume(first, battleId);
        Consume(second, battleId);
        events.Add(new MatchmakingEvent(MatchmakingEventKind.ParticipationConfirmed, PlayerId: confirmer, GroupId: group.GroupId));
        events.Add(new MatchmakingEvent(MatchmakingEventKind.AllParticipantsConfirmed, GroupId: group.GroupId));
        events.Add(new MatchmakingEvent(MatchmakingEventKind.CreateBattle, GroupId: group.GroupId));
        events.Add(new MatchmakingEvent(MatchmakingEventKind.BattleCreated, GroupId: group.GroupId, BattleId: battleId));
    }

    private void Consume(ApplicationState application, BattleId battleId)
    {
        var snapshot = application.Snapshot;
        applications[snapshot.ApplicationId] = application with { Status = ApplicationStatus.Consumed, GroupId = null };
        participation[snapshot.PlayerId] = new PlayerParticipation(null, battleId);
    }

    private Guid NextBattleEntityId()
    {
        var id = newBattleEntityId();
        return id != Guid.Empty ? id : throw new InvalidOperationException("Generated battle and fleet IDs must be nonempty.");
    }

    private sealed class BattleEntry(BattleCreated created)
    {
        internal BattleCreated Created { get; } = created;
        internal BattleEndReason? EndReason { get; set; }
        internal bool Delivered { get; set; }
        internal bool Delivering { get; set; }
    }
}
