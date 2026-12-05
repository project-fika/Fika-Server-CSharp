using FikaServer.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Common;
using System.Reflection;

namespace FikaServer.Overrides.Callbacks;

[Injectable]
public sealed class ExitMatchOverride : AbstractPatch
{
    private static MatchService _matchService = default!;

    public ExitMatchOverride(MatchService matchService)
    {
        _matchService = matchService;
    }

    protected override MethodBase GetTargetMethod()
    {
        return typeof(MatchCallbacks).GetMethod(nameof(MatchCallbacks.ExitMatch))!;
    }
    
    [PatchPrefix]
    public static void Prefix(MongoId sessionID)
    {
        var matchId = _matchService.GetReconnectMatchId(sessionID);
        if (matchId != null)
        {
            _matchService.RemovePlayerFromMatch(matchId.Value, sessionID);
        }
    }
}
