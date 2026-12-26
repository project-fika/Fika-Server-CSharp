using FikaServer.Helpers;
using FikaServer.Models.Fika.Routes.Headless;
using FikaServer.Models.Fika.Routes.Raid;
using FikaServer.Models.Fika.Routes.Raid.Create;
using FikaServer.Models.Fika.Routes.Raid.Host;
using FikaServer.Models.Fika.Routes.Raid.Join;
using FikaServer.Models.Fika.Routes.Raid.Leave;
using FikaServer.Models.Fika.Routes.Raid.Settings;
using FikaServer.Models.Fika.WebSocket.Notifications;
using FikaServer.Services;
using FikaServer.Services.Headless;
using FikaServer.WebSockets;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.InRaid;

namespace FikaServer.Controllers;

[Injectable]
public class RaidController(MatchService matchService, HeadlessHelper headlessHelper,
    HeadlessService headlessService,
    ISptLogger<RaidController> logger,
    InRaidController inraidController,
    NotificationWebSocket notificationWebSocket,
    WebhookService webhookService)
{
    /// <summary>
    /// Handle /fika/raid/create
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<FikaRaidCreateResponse> HandleRaidCreate(FikaRaidCreateRequestData request, MongoId sessionId)
    {
        var hostUsername = request.HostUsername;

        if (headlessHelper.IsHeadlessClient(request.ServerId))
        {
            hostUsername = headlessHelper.GetHeadlessNickname(request.ServerId);
        }

        if (headlessService.HeadlessClients.TryGetValue(request.ServerId, out var headlessClientInfo))
        {
            // Generating the loot takes a while
            headlessClientInfo.ReserveForMatch();
        }

        var requesterName = headlessHelper.GetRequesterUsername(request.ServerId)
            ?? hostUsername;

        await notificationWebSocket.BroadcastAsync(new StartRaidNotification
        {
            Nickname = hostUsername,
            Location = request.Settings!.Location!,
            IsHeadlessRaid = headlessHelper.IsHeadlessClient(request.ServerId),
            HeadlessRequesterName = requesterName,
            RaidTime = request.Time
        });

        await webhookService.SendWebhookMessage($"{requesterName} has started a {request.Side} raid on {request.Settings!.Location!.ToLower().ToFikaLocation()}.");

        var success = await matchService.CreateMatch(request, sessionId);
        if (headlessClientInfo != null)
        {
            if (success)
            {
                headlessClientInfo.ReserveForRaid();
            }
            else
            {
                headlessClientInfo.Reset();
            }
        }

        return new FikaRaidCreateResponse
        {
            Success = success
        };
    }

    /// <summary>
    /// Handle /fika/raid/join
    /// </summary>
    /// <param name="request">The join request data</param>
    /// <returns>A new <see cref="FikaRaidJoinResponse"/></returns>
    public FikaRaidJoinResponse HandleRaidJoin(FikaRaidJoinRequestData request)
    {
        var match = matchService.GetMatch(request.ServerId)!;

        return new FikaRaidJoinResponse
        {
            ServerId = request.ServerId,
            ServerGuid = match!.ServerGuid,
            Timestamp = match.Timestamp,
            GameVersion = match.GameVersion,
            CRC32 = match.CRC32,
            RaidCode = match.RaidCode,
        };
    }

    /// <summary>
    /// Handle /fika/raid/leave
    /// </summary>
    /// <param name="request"></param>
    public void HandleRaidLeave(FikaRaidLeaveRequestData request)
    {
        if (request.ServerId == request.ProfileId)
        {
            matchService.EndMatch(request.ServerId, Models.Enums.EFikaMatchEndSessionMessage.HostShutdown);
            return;
        }

        matchService.RemovePlayerFromMatch(request.ServerId, request.ProfileId);
    }

    /// <summary>
    /// Handle /fika/raid/gethost
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public FikaRaidGethostResponse? HandleRaidGetHost(FikaRaidServerIdRequestData request)
    {
        var match = matchService.GetMatch(request.ServerId);

        if (match == null)
        {
            return null;
        }

        return new FikaRaidGethostResponse
        {
            Ips = match.Ips,
            ServerGuid = match.ServerGuid,
            Port = match.Port,
            NatPunch = match.NatPunch,
            UseFikaNatPunchServer = match.UseFikaNatPunchServer,
            IsHeadless = match.IsHeadless,
        };
    }

    /// <summary>
    /// Handle /fika/raid/getsettings
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public FikaRaidSettingsResponse? HandleRaidGetSettings(FikaRaidServerIdRequestData request)
    {
        var match = matchService.GetMatch(request.ServerId);

        if (match == null)
        {
            logger.Error($"Could not find match with id {request.ServerId}");
            return null;
        }

        return new FikaRaidSettingsResponse
        {
            Received = true,
            MetabolismDisabled = match.RaidConfig!.MetabolismDisabled!.Value,
            CustomRaidSettings = match.CustomRaidSettings,
            PlayersSpawnPlace = match.RaidConfig!.PlayersSpawnPlace!.Value,
            HourOfDay = match.RaidConfig!.TimeAndWeatherSettings!.HourOfDay!.Value,
            TimeFlowType = match.RaidConfig!.TimeAndWeatherSettings!.TimeFlowType!.Value
        };
    }

    /// <summary>
    /// Handle /fika/raid/headless/start
    /// </summary>
    /// <param name="sessionID"></param>
    /// <param name="info"></param>
    /// <returns></returns>
    public async Task<StartHeadlessResponse> HandleRaidStartHeadless(MongoId sessionID, StartHeadlessRequest info)
    {
        if (!headlessHelper.IsHeadlessClientAvailable(info.HeadlessSessionID))
        {
            return new StartHeadlessResponse
            {
                MatchId = null,
                Error = "This headless client is not available."
            };
        }

        if (headlessHelper.IsHeadlessClient(sessionID))
        {
            return new StartHeadlessResponse
            {
                MatchId = null,
                Error = "You are trying to connect to a headless client while having Fika.Headless installed. Please remove Fika.Headless from your client and try again."
            };
        }

        var headlessClientId = await headlessService.StartHeadlessRaid(info.HeadlessSessionID, sessionID, info);

        if (headlessClientId == null)
        {
            // Without an error the player waits for a raid that never starts
            return new StartHeadlessResponse
            {
                MatchId = null,
                Error = "This headless client is not available."
            };
        }

        logger.Info($"Sent WS FikaHeadlessStartRaid to {headlessClientId}");

        return new StartHeadlessResponse
        {
            // This really isn't required, I just want to make sure on the client
            MatchId = headlessClientId,
            Error = null
        };
    }

    /// <summary>
    /// Handle /fika/raid/registerPlayer
    /// </summary>
    /// <param name="SessionID"></param>
    /// <param name="info"></param>
    public void HandleRaidRegisterPlayer(MongoId SessionID, RegisterPlayerRequestData info)
    {
        inraidController.AddPlayer(SessionID, info);
    }
}
