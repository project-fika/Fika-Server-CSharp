using FikaServer.Models.Fika.Config;
using FikaServer.Models.Fika.SendItem;
using FikaServer.Models.Fika.WebSocket.Notifications;
using FikaServer.WebSockets;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace FikaServer.Controllers;

[Injectable]
public class SendItemController(ISptLogger<SendItemController> logger, EventOutputHolder eventOutputHolder,
    MailSendService mailSendService, InventoryHelper inventoryHelper, SaveServer saveServer, HttpResponseUtil httpResponseUtil,
    FikaServerConfig fikaServerConfig, NotificationWebSocket notificationWebSocket)
{
    public async ValueTask<ItemEventRouterResponse> SendItem(SendItemRequestData body, MongoId sessionId)
    {
        var output = eventOutputHolder.GetOutput(sessionId);

        if (body is null || body.ItemIds is null || body.Target is null)
        {
            return httpResponseUtil.AppendErrorToOutput(output, "Missing data in body");
        }

        var senderProfile = saveServer.GetProfile(sessionId);

        if (!saveServer.ProfileExists(body.Target))
        {
            return httpResponseUtil.AppendErrorToOutput(output, "Target profile not found");
        }

        logger.Info($"{body.ItemIds.Length} items are going to sessionID: {body.Target}");

        var senderItems = senderProfile.CharacterData?.PmcData?.Inventory?.Items ?? [];
        var itemsToSend = body.ItemIds
            .SelectMany(id => senderItems.GetItemWithChildren(id))
            .Distinct()
            .ToList();

        if (itemsToSend.Count == 0)
        {
            return httpResponseUtil.AppendErrorToOutput(output, "Item not found in inventory");
        }

        foreach (var item in itemsToSend.Where(item => item.SlotId == "hideout"))
        {
            item.SlotId = "main";
        }

        if (fikaServerConfig.Server.SentItemsLoseFIR)
        {
            foreach (var item in itemsToSend)
            {
                item.Upd ??= new();
                item.Upd.SpawnedInSession = false;
            }
        }

        mailSendService.SendSystemMessageToPlayer(body.Target,
            $"You have received a gift from {senderProfile?.CharacterData?.PmcData?.Info?.Nickname ?? "Unknown"}",
            itemsToSend, fikaServerConfig.Server.ItemSendingStorageTime * 86_400); // days * seconds per day
        foreach (var itemId in body.ItemIds)
        {
            inventoryHelper.RemoveItem(senderProfile!.CharacterData!.PmcData!, itemId, sessionId, output);
        }

        var stackCount = itemsToSend.Count > 1
            ? 1d
            : itemsToSend[0].Upd?.StackObjectsCount.GetValueOrDefault() ?? 1d;

        await notificationWebSocket.SendAsync(body.Target, new ReceivedSentItemNotification
        {
            Nickname = senderProfile?.CharacterData?.PmcData?.Info?.Nickname ?? "Unknown",
            TargetId = body.Target,
            ItemName = $"{itemsToSend[0].Template} ShortName",
            StackCount = stackCount,
            Multiple = itemsToSend.Count > 1
        });

        return output;
    }

    public Dictionary<string, string> HandleAvailableReceivers(string sessionID)
    {
        Dictionary<string, string> result = [];

        if (!saveServer.ProfileExists(sessionID))
        {
            return result;
        }

        var sender = saveServer.GetProfile(sessionID);

        foreach (var profileKvP in saveServer.GetProfiles())
        {
            var profile = profileKvP.Value;

            // Skip freshly created profiles as they would cause an error
            if (profile.CharacterData?.PmcData?.Info is null)
            {
                continue;
            }

            // Skip headless clients
            if (profile.IsHeadlessProfile())
            {
                continue;
            }

            var Nickname = profile.CharacterData.PmcData?.Info?.Nickname;

            // Skip if the same user already exists in the results
            if (result.ContainsKey(Nickname))
            {
                continue;
            }

            // Skip if the profile is the sender himself
            if (Nickname == sender.CharacterData.PmcData.Info.Nickname)
            {
                continue;
            }

            result.Add(Nickname, profile.ProfileInfo.ProfileId);
        }

        return result;
    }
}
