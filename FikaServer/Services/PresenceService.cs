using FikaServer.Models.Enums;
using FikaServer.Models.Fika.Presence;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using System.Collections.Concurrent;

namespace FikaServer.Services;

[Injectable(InjectionType.Singleton)]
public class PresenceService(SaveServer saveServer, TimeUtil timeUtil, ISptLogger<PresenceService> logger)
{
    public List<FikaPlayerPresence> AllPlayersPresence
    {
        get
        {
            return [.. _onlinePlayers.Values];
        }
    }

    private readonly ConcurrentDictionary<MongoId, FikaPlayerPresence> _onlinePlayers = [];

    public FikaPlayerPresence? GetPlayerPresence(MongoId profileId)
    {
        if (_onlinePlayers.TryGetValue(profileId, out var playerPresence))
        {
            return playerPresence;
        }

        return null;
    }

    public void AddPlayerPresence(MongoId sessionID)
    {
        if (_onlinePlayers.ContainsKey(sessionID))
        {
            return;
        }

        // A new account connects before its character exists, so it has no nickname or level yet
        var pmcInfo = saveServer.GetProfile(sessionID)?.CharacterData?.PmcData?.Info;
        if (pmcInfo == null)
        {
            return;
        }

        FikaPlayerPresence data = new()
        {
            Nickname = pmcInfo.Nickname,
            Level = pmcInfo.Level ?? 0,
            Activity = EFikaPlayerPresences.IN_MENU,
            ActivityStartedTimestamp = timeUtil.GetTimeStamp()
        };

        logger.Debug($"[Fika Presence] Adding player: {data.Nickname}");

        _onlinePlayers.TryAdd(sessionID, data);
    }

    public void UpdatePlayerPresence(MongoId sessionID, FikaSetPresence NewPresence)
    {
        if (!_onlinePlayers.TryGetValue(sessionID, out var currentPresence))
        {
            return;
        }

        var pmcInfo = saveServer.GetProfile(sessionID)?.CharacterData?.PmcData?.Info;
        if (pmcInfo == null)
        {
            return;
        }

        _onlinePlayers.TryUpdate(sessionID, new FikaPlayerPresence
        {
            Nickname = pmcInfo.Nickname,
            Level = pmcInfo.Level ?? 0,
            Activity = NewPresence.Activity,
            ActivityStartedTimestamp = timeUtil.GetTimeStamp(),
            RaidInformation = NewPresence.RaidInformation
        }, currentPresence);
    }

    public void RemovePlayerPresence(MongoId sessionID)
    {
        _onlinePlayers.TryRemove(sessionID, out _);
    }

    public void UpdateMatchStatus(MongoId matchId, EFikaMatchStatus status)
    {
        var matchPlayers = AllPlayersPresence
            .Where(mp => mp.RaidInformation?.MatchId == matchId);

        foreach (var matchPlayer in matchPlayers)
        {
            matchPlayer.RaidInformation!.Started = status != EFikaMatchStatus.COMPLETE;
        }
    }
}
