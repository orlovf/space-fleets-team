using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public sealed class BattleInitializer : IBattleInitializer
{
    private static readonly TimeSpan ConnectWindow = TimeSpan.FromSeconds(30);
    private readonly Dictionary<BattleId, BattleCreated> battles = new();

    public BattleCreated? GetBattle(BattleId id)
    {
        lock (battles)
            return battles.GetValueOrDefault(id);
    }

    public BattleId Accept(BattleCreated battle)
    {
        ArgumentNullException.ThrowIfNull(battle);
        lock (battles)
        {
            // Compare replays first: even a changed deadline conflicts with the original snapshot.
            if (battles.TryGetValue(battle.BattleId, out var registered))
            {
                if (registered != battle)
                    throw new BattleConflictException(battle.BattleId);

                return registered.BattleId;
            }

            Validate(battle);
            battles.Add(battle.BattleId, battle);
            return battle.BattleId;
        }
    }

    private static void Validate(BattleCreated battle)
    {
        if (battle.BattleId == default || battle.GroupId == default)
            throw new ArgumentException("Battle and group IDs must be nonempty.", nameof(battle));

        if (battle.ConnectDeadline - battle.CreatedAt != ConnectWindow)
            throw new ArgumentException("The connection window must be 30 seconds from creation.", nameof(battle));

        if (!RuleProfile.IsCompleteForV1(battle.SelectedProfile))
            throw new ArgumentException("A complete v1 rule profile is required.", nameof(battle));

        if (battle.Participants.IsDefault || battle.Participants.Length != 2)
            throw new ArgumentException("Exactly two participants are required.", nameof(battle));

        var first = battle.Participants[0];
        var second = battle.Participants[1];
        if (!IsComplete(first) || !IsComplete(second) ||
            first.PlayerId == second.PlayerId || first.ApplicationId == second.ApplicationId || first.FleetId == second.FleetId)
            throw new ArgumentException("Both participants need distinct players, applications and fleets and a pinned bot.", nameof(battle));
    }

    private static bool IsComplete(BattleParticipant? participant) =>
        participant is not null &&
        participant.PlayerId != default &&
        participant.ApplicationId != default &&
        participant.FleetId != default &&
        participant.Bot is not null &&
        !string.IsNullOrWhiteSpace(participant.Bot.BotId) &&
        !string.IsNullOrWhiteSpace(participant.Bot.Version);
}
