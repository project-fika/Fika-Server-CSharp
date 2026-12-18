using SPTarkov.Server.Core.Models.Common;
using System.Text.Json.Serialization;

namespace FikaServer.Models.Fika.Config;

public record FikaConfigServer
{
    [JsonPropertyName("SPT")]
    public FikaSPTServerConfig SPT { get; set; } = new();

    [JsonPropertyName("webhook")]
    public FikaWebhookConfig Webhook { get; set; } = new();

    [JsonPropertyName("allowItemSending")]
    public bool AllowItemSending { get; set; } = true;

    [JsonPropertyName("itemSendingStorageTime")]
    public int ItemSendingStorageTime { get; set; } = 7;

    [JsonPropertyName("sentItemsLoseFIR")]
    public bool SentItemsLoseFIR { get; set; } = true;

    [JsonPropertyName("launcherListAllProfiles")]
    public bool LauncherListAllProfiles { get; set; } = true;

    [JsonPropertyName("sessionTimeout")]
    public int SessionTimeout { get; set; } = 5;

    [JsonPropertyName("showDevProfile")]
    public bool ShowDevProfile { get; set; } = true;

    [JsonPropertyName("showNonStandardProfile")]
    public bool ShowNonStandardProfile { get; set; } = true;

    [JsonPropertyName("logClientModsInConsole")]
    public bool LogClientModsInConsole { get; set; } = false;

    [JsonPropertyName("adminIds")]
    public List<MongoId> AdminIds { get; set; } = [];

    [JsonPropertyName("apiKey")]
    public string ApiKey { get; set; } = string.Empty;
}

public record FikaSPTServerConfig
{
    [JsonPropertyName("http")]
    public FikaSPTHttpServerConfig Http { get; set; } = new();

    [JsonPropertyName("disableSPTChatBots")]
    public bool DisableSPTChatBots { get; set; }
}

public record FikaSPTHttpServerConfig
{
    [JsonPropertyName("ip")]
    public string Ip { get; set; } = "0.0.0.0";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 6969;

    [JsonPropertyName("backendIp")]
    public string BackendIp { get; set; } = "0.0.0.0";

    [JsonPropertyName("backendPort")]
    public int BackendPort { get; set; } = 6969;

    [JsonPropertyName("trustedProxies")]
    public List<string> TrustedProxies { get; set; } = [];
}

public record FikaWebhookConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "Fika Server";

    [JsonPropertyName("avatarUrl")]
    public string AvatarURL { get; set; } = "https://github.com/project-fika/Fika-Server-CSharp/blob/main/FikaWebApp/wwwroot/images/FIKA_LOGO.png?raw=true";

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}