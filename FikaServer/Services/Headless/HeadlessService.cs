using FikaServer.Models.Enums;
using FikaServer.Models.Fika.Config;
using FikaServer.Models.Fika.Headless;
using FikaServer.Models.Fika.Routes.Headless;
using FikaServer.WebSockets;
using Spectre.Console;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace FikaServer.Services.Headless;

[Injectable(InjectionType.Singleton)]
public class HeadlessService(ISptLogger<HeadlessService> logger,
    HeadlessRequesterWebSocket headlessRequesterWebSocket, JsonUtil jsonUtil,
    FikaServerConfig fikaServerConfig, SaveServer saveServer)
{
    public ConcurrentDictionary<MongoId, HeadlessClientInfo> HeadlessClients { get; } = [];

    /// <summary>
    /// Begin setting up a raid for a headless client
    /// </summary>
    /// <returns>returns the SessionID of the headless client that is starting this raid, returns null if no client could be found or there was an error.</returns>
    public async Task<string?> StartHeadlessRaid(string headlessSessionID, string requesterSessionID, StartHeadlessRequest info)
    {
        if (!HeadlessClients.TryGetValue(headlessSessionID, out var headlessClientInfo))
        {
            logger.LogWithColor($"Could not find HeadlessSessionID '{headlessSessionID}'", Color.Red);
            return null;
        }

        if (headlessClientInfo.State is not EHeadlessStatus.READY)
        {
            logger.LogWithColor($"HeadlessSessionID '{headlessSessionID}' was not ready, was {headlessClientInfo.State}", Color.Yellow);
            return null;
        }

        var webSocket = headlessClientInfo.WebSocket;
        if (webSocket == null)
        {
            return null;
        }

        if (webSocket.State is WebSocketState.Closed)
        {
            return null;
        }

        StartHeadlessRaid startHeadlessRequest = new(info);
        var data = jsonUtil.Serialize(startHeadlessRequest)
            ?? throw new NullReferenceException("StartHeadlessRaid:: Data was null after serializing");

        if (!headlessClientInfo.TryStartRaid(requesterSessionID))
        {
            logger.LogWithColor($"HeadlessSessionID '{headlessSessionID}' was already requested", Color.Yellow);
            return null;
        }

        try
        {
            await webSocket.SendAsync(Encoding.UTF8.GetBytes(data),
                WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.Error($"Could not send the raid to HeadlessSessionID '{headlessSessionID}': {ex.Message}", ex);
            headlessClientInfo.Reset();
            return null;
        }

        return headlessSessionID;
    }

    /// <summary>
    /// Sends a join message to the requester of a headless client
    /// </summary>
    public async Task SendJoinMessageToRequester(string headlessClientId)
    {
        if (!HeadlessClients.TryGetValue(headlessClientId, out var headlessClientInfo))
        {
            logger.LogWithColor($"Could not find HeadlessSessionID '{headlessClientId}'", Color.Red);
            return;
        }

        if (headlessClientInfo.State is not EHeadlessStatus.READY)
        {
            logger.LogWithColor($"HeadlessSessionID '{headlessClientId}' was not ready, was {headlessClientInfo.State}", Color.Yellow);
            return;
        }

        headlessClientInfo.State = EHeadlessStatus.IN_RAID;

        await headlessRequesterWebSocket.SendAsync(headlessClientInfo.RequesterSessionID,
            new HeadlessRequesterJoinRaid(headlessClientId));
    }

    /// <summary>
    /// Adds a player to the given headless client id
    /// </summary>
    /// <param name="headlessClientId">The id of the headless client</param>
    /// <param name="sessionID">The id of the player</param>
    /// <exception cref="NullReferenceException"></exception>
    public void AddPlayerToHeadlessMatch(MongoId headlessClientId, MongoId sessionID)
    {
        if (HeadlessClients.TryGetValue(headlessClientId, out var headlessClientInfo))
        {
            if (headlessClientInfo == null)
            {
                throw new NullReferenceException($"AddPlayerToHeadlessMatch:: HeadlessClientInfo was null on {headlessClientId}");
            }

            headlessClientInfo.Players.Add(sessionID);

            if (!fikaServerConfig.Headless.SetLevelToAverageOfLobby)
            {
                // Doing this everytime is unecessary if we're not setting the average level so only set it once the original requester of the headless joins.
                if (headlessClientInfo!.RequesterSessionID! == sessionID)
                {
                    CalculateAndSetHeadlessLevel(headlessClientId);
                }
            }
            else
            {
                CalculateAndSetHeadlessLevel(headlessClientId);
            }
        }
    }

    /// <summary>
    /// Sets the headless client to a specific level
    /// </summary>
    /// <remarks>Mainly used for transits</remarks>
    /// <param name="headlessClientId">The id of the client</param>
    /// <exception cref="NullReferenceException"></exception>
    public void SetHeadlessLevel(MongoId headlessClientId)
    {
        if (!HeadlessClients.TryGetValue(headlessClientId, out var clientInfo))
        {
            throw new NullReferenceException($"Could not find headlessClientId '{headlessClientId}'");
        }

        var headlessProfile = saveServer.GetProfile(headlessClientId)
                ?? throw new NullReferenceException($"Could not find headlessProfile {headlessClientId}");

        headlessProfile.CharacterData!.PmcData!.Info!.Level = clientInfo.Level;
    }

    /// <summary>
    /// Calculates the level of the headless client for the raid
    /// </summary>
    /// <param name="headlessClientId">The id of the client</param>
    /// <exception cref="NullReferenceException"></exception>
    public void CalculateAndSetHeadlessLevel(MongoId headlessClientId)
    {
        if (!HeadlessClients.TryGetValue(headlessClientId, out var headlessClientInfo))
        {
            throw new NullReferenceException($"Could not find headlessClientId '{headlessClientId}'");
        }

        if (headlessClientInfo.State is not EHeadlessStatus.IN_RAID)
        {
            return;
        }

        var headlessProfile = saveServer.GetProfile(headlessClientId)
            ?? throw new NullReferenceException($"Could not find headlessProfile {headlessClientId}");

        var baseHeadlessLevel = 1;
        var countedPlayers = 0; // count only valid, non-headless players

        foreach (var profileId in headlessClientInfo.Players)
        {
            var profile = saveServer.GetProfile(profileId);
            if (profile?.IsHeadlessProfile() != false)
            {
                continue;
            }

            baseHeadlessLevel += profile.CharacterData.PmcData.Info.Level ?? 1;
            countedPlayers++;
        }

        // avoid division by zero
        if (countedPlayers > 0)
        {
            baseHeadlessLevel = Math.Max(1, baseHeadlessLevel / countedPlayers);
        }
        else
        {
            baseHeadlessLevel = 1;
        }

        if (logger.IsLogEnabled(LogLevel.Debug))
        {
            logger.Log(LogLevel.Debug,
                $"[{headlessClientId}] Settings headless level to: {baseHeadlessLevel} | Players: {countedPlayers}");
        }

        headlessProfile.CharacterData.PmcData.Info.Level = baseHeadlessLevel;
        headlessClientInfo.Level = baseHeadlessLevel;
    }

    /// <summary>
    /// End the raid for the specified headless client, sets the state back to READY so that he can be requested to host again.
    /// </summary>
    public void EndHeadlessRaid(string headlessClientId)
    {
        if (!HeadlessClients.TryGetValue(headlessClientId, out var headlessClientInfo))
        {
            logger.LogWithColor($"EndHeadlessRaid:: Could not find '{headlessClientId}' to remove");
            return;
        }

        headlessClientInfo.Reset();
    }
}
