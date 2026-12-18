using FikaServer.Callbacks;
using FikaServer.Models.Fika.Presence;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;

namespace FikaServer.Routers.Static;

[Injectable(TypePriority = OnLoadOrder.Routers)]
public class PresenceStaticRouter(PresenceCallbacks fikaPresenceCallbacks, JsonUtil jsonUtil) : StaticRouter(jsonUtil, [
        new RouteAction<EmptyRequestData>(
            "/fika/presence/get",
            async (
                url,
                info,
                sessionId,
                output,
                cancellationToken
            ) => await fikaPresenceCallbacks.HandleGetPresence(url, info, sessionId)),
        new RouteAction<FikaSetPresence>(
            "/fika/presence/set",
            async (
                url,
                info,
                sessionId,
                output,
                cancellationToken
            ) => await fikaPresenceCallbacks.HandleSetPresence(url, info, sessionId)
            ),
        new RouteAction<FikaSetPresence>(
            "/fika/presence/setget",
            async (
                url,
                info,
                sessionId,
                output,
                cancellationToken
            ) => await fikaPresenceCallbacks.HandleSetGetPresence(url, info, sessionId)
            ),
    ])
{
}
