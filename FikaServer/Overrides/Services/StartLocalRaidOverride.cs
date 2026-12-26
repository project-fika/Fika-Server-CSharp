using FikaServer.Services;
using FikaServer.Services.Headless;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using System.Reflection;

namespace FikaServer.Overrides.Services;

[Injectable]
public sealed class StartLocalRaidOverride : AbstractPatch
{
    private static MatchService _matchService = default!;
    private static LocationLifecycleService _locationLifeCycleService = default!;
    private static HeadlessService _headlessService = default!;
    private static GlobalTable _globalTable = default!;
    private static TemplateTable _templateTable = default!;
    private static SeasonalEventConfig _seasonalEventConfig = default!;
    private static ProfileHelper _profileHelper = default!;
    private static TimeUtil _timeUtil = default!;
    private static ProfileActivityService _profileActivityService = default!;
    private static BotNameService _botNameService = default!;


    public StartLocalRaidOverride(MatchService matchService, LocationLifecycleService locationLifecycleService,
        HeadlessService headlessService, GlobalTable globalTable, TemplateTable templateTable, SeasonalEventConfig seasonalEventConfig,
        ProfileHelper profileHelper, TimeUtil timeUtil, ProfileActivityService profileActivityService, BotNameService botNameService)
    {
        _matchService = matchService;
        _locationLifeCycleService = locationLifecycleService;
        _headlessService = headlessService;
        _globalTable = globalTable;
        _templateTable = templateTable;
        _seasonalEventConfig = seasonalEventConfig;
        _profileHelper = profileHelper;
        _timeUtil = timeUtil;
        _profileActivityService = profileActivityService;
        _botNameService = botNameService;
    }

    protected override MethodBase GetTargetMethod()
    {
        return typeof(LocationLifecycleService)
            .GetMethod(nameof(LocationLifecycleService.StartLocalRaidAsync))!;
    }

    [PatchPrefix]
    public static bool Prefix(MongoId sessionId, StartLocalRaidRequestData request, CancellationToken cancellationToken,
        ref Task<StartLocalRaidResponseData> __result)
    {
        __result = StartLocalRaidAsync(sessionId, request, cancellationToken);

        return false;
    }

    private static async Task<StartLocalRaidResponseData> StartLocalRaidAsync(MongoId sessionId, StartLocalRaidRequestData request,
        CancellationToken cancellationToken)
    {
        LocationBase location;

        var matchId = _matchService.GetMatchIdByProfile(sessionId);

        if (string.IsNullOrEmpty(matchId))
        {
            // player isn't in a Fika match, generate new loot
            location = _locationLifeCycleService.GenerateLocationAndLoot(sessionId, request!.Location!, !request!.ShouldSkipLootGeneration ?? true);
        }
        else
        {
            // player is in a Fika match, use match location loot and regen if transit
            var match = _matchService.GetMatch(matchId);
            if (match != null && match.Players.TryGetValue(sessionId, out var player))
            {
                player.IsTransiting = false;
            }

            if (matchId == sessionId)
            {
                // force another level set due to transits
                if (match!.IsHeadless)
                {
                    _headlessService.SetHeadlessLevel(sessionId);
                }

                match!.Raids++;
                if (match.Raids > 1)
                {
                    match.LocationData = _locationLifeCycleService.GenerateLocationAndLoot(sessionId, request!.Location!, !request!.ShouldSkipLootGeneration ?? true);
                }
            }

            location = match!.LocationData;
        }

        var playerProfile = _profileHelper.GetFullProfile(sessionId);

        var isSide = (bool)typeof(LocationLifecycleService)
            .GetMethod("IsSide", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(_locationLifeCycleService, [request.PlayerSide!, "pmc"])!;
        typeof(LocationLifecycleService)
            .GetMethod("ResetSkillPointsEarnedDuringRaid", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(_locationLifeCycleService, [isSide
                ? playerProfile!.CharacterData!.PmcData!.Skills!.Common
                : playerProfile!.CharacterData!.ScavData!.Skills!.Common]);

        var transitionType = TransitionType.NONE;

        if (request.TransitionType is TransitionType flags)
        {
            if (flags.HasFlag(TransitionType.COMMON))
            {
                transitionType = TransitionType.COMMON;
            }

            if (flags.HasFlag(TransitionType.EVENT))
            {
                transitionType = TransitionType.EVENT;
            }
        }

        var isRundansActive = _globalTable.Configuration.RunddansSettings.Active;

        if (transitionType == TransitionType.EVENT)
        {
            // Handle Runddans / Khorovod event
            if (isRundansActive && location.Transits is not null)
            {
                // Get whitelist for maps transits, event should have 1 only
                var matchingTransitWhitelist = _seasonalEventConfig.KhorovodEventTransitWhitelist.GetValueOrDefault(
                    location.Id.ToLowerInvariant(),
                    []
                );

                foreach (var transit in location.Transits)
                {
                    // ActivateAfterSeconds sets the timer on the generator, events is needed because it is checked again in the client
                    // To enable certain stuff for the Khorovod event
                    if (matchingTransitWhitelist.Contains(transit.Id))
                    {
                        transit.ActivateAfterSeconds = 300;
                        transit.Events = true;
                    }
                    else
                    {
                        // Disable the other transits in this event, people are only allowed to transit to certain points
                        transit.IsActive = false;
                    }
                }
            }
        }

        StartLocalRaidResponseData result = new()
        {
            ServerId = $"{request.Location}.{request.PlayerSide}.{_timeUtil.GetTimeStamp()}",
            ServerSettings = _templateTable.LocationServices,
            Profile = new ProfileInsuredItems
            {
                InsuredItems = playerProfile!.CharacterData!.PmcData!.InsuredItems
            },
            LocationLoot = location,
            TransitionType = transitionType,
            Transition = new Transition
            {
                TransitionType = transitionType,
                TransitionRaidId = new MongoId(),
                TransitionCount = 0,
                VisitedLocations = []
            },
            ExcludedBosses = []
        };

        // Only has value when transitioning into map from previous one
        if (request.Transition != null)
        {
            result.Transition = request.Transition;
        }

        // Get data stored at end of previous raid (if any)
        var transitionData = _profileActivityService.GetProfileActivityRaidData(sessionId).LocationTransit;

        if (transitionData != null)
        {
            result.Transition.TransitionType = transitionType;
            result.Transition.TransitionRaidId = transitionData.TransitionRaidId;
            result.Transition.TransitionCount += 1;

            if (result.Transition.VisitedLocations == null)
            {
                result.Transition.VisitedLocations = [transitionData!.SptLastVisitedLocation!];
            }
            else
            {
                result.Transition.VisitedLocations.Add(transitionData!.SptLastVisitedLocation!);
            }

            // Complete, clean up
            _profileActivityService.GetProfileActivityRaidData(sessionId).LocationTransit = null;
        }

        if (string.IsNullOrEmpty(matchId) || sessionId == matchId.Value)
        {
            // Apply changes from pmcConfig to bot hostility values
            typeof(LocationLifecycleService)
                .GetMethod("AdjustBotHostilitySettings", BindingFlags.NonPublic | BindingFlags.Instance)?
                .Invoke(_locationLifeCycleService, [result.LocationLoot]);
            typeof(LocationLifecycleService)
                .GetMethod("AdjustExtracts", BindingFlags.NonPublic | BindingFlags.Instance)?
                .Invoke(_locationLifeCycleService, [request.PlayerSide, request.Location, result.LocationLoot]);

            // Clear bot cache ready for bot generation call that occurs after this
            _botNameService.ClearNameCache();

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        }

        // Handle Player Inventory Wiping checks for alt-f4 prevention
        typeof(LocationLifecycleService)
            .GetMethod("HandlePreRaidInventoryChecks", BindingFlags.NonPublic | BindingFlags.Instance)?
            .Invoke(_locationLifeCycleService, [request.PlayerSide, playerProfile.CharacterData.PmcData, sessionId]);

        return result;
    }
}
