using FikaServer.Models.Enums;
using SPTarkov.Server.Core.Models.Common;
using System.Diagnostics.CodeAnalysis;

namespace FikaServer.Models.Fika.Headless;

/// <summary>
/// Record containing data for a headless client
/// </summary>
public record HeadlessClientInfo
{
    [SetsRequiredMembers]
    public HeadlessClientInfo(System.Net.WebSockets.WebSocket webSocket, EHeadlessStatus state)
    {
        WebSocket = webSocket;
        State = state;
    }

    /// <summary>
    /// Websocket of the headless client
    /// </summary>
    public required System.Net.WebSockets.WebSocket WebSocket { get; set; }
    /// <summary>
    /// State of the headless client
    /// </summary>
    public required EHeadlessStatus State { get; set; }
    /// <summary>
    /// The players that are playing on this headless client, only set if the state is IN_RAID
    /// </summary>
    public List<MongoId> Players { get; set; } = [];
    /// <summary>
    /// SessionID of the person who has requested the headless client, it will only ever be set if the status is IN_RAID
    /// </summary>
    public string? RequesterSessionID { get; set; }
    /// <summary>
    /// Allows for checking if the requester has been notified the match has started through the requester WebSocket so he can auto-join
    /// </summary>
    public bool? HasNotifiedRequester { get; set; }
    /// <summary>
    /// The current level of the headless, mainly used for transits
    /// </summary>
    public int Level { get; set; }

    private readonly Lock _requestLock = new();
    private DateTime _reservedUntil = DateTime.MinValue;

    /// <summary>
    /// If a raid can be requested. The state stays READY until the raid has loaded, so an accepted request reserves the client
    /// </summary>
    public bool IsAvailable
    {
        get
        {
            return State is EHeadlessStatus.READY && DateTime.UtcNow > _reservedUntil;
        }
    }

    /// <summary>
    /// Sets the info of the client after starting a raid and reserves it, unless someone else was faster
    /// </summary>
    /// <param name="requestId">The id who requested the raid</param>
    /// <returns>Returns true if the raid can be started, returns false if the client isn't available.</returns>
    public bool TryStartRaid(string requestId)
    {
        lock (_requestLock)
        {
            if (!IsAvailable)
            {
                return false;
            }

            RequesterSessionID = requestId;
            HasNotifiedRequester = false;
            ReserveForMatch();
            return true;
        }
    }

    /// <summary>
    /// Reserves the client until its match should have been created, so it doesn't stay reserved if it can't start the raid. <br/>
    /// It can take a minute to get back to the menu from the last raid
    /// </summary>
    public void ReserveForMatch()
    {
        _reservedUntil = DateTime.UtcNow.AddMinutes(2);
    }

    /// <summary>
    /// Reserves the client until <see cref="Reset"/>
    /// </summary>
    public void ReserveForRaid()
    {
        _reservedUntil = DateTime.MaxValue;
    }

    /// <summary>
    /// Resets the data of the <see cref="HeadlessClientInfo"/>
    /// </summary>
    public void Reset()
    {
        State = EHeadlessStatus.READY;
        Players.Clear();
        RequesterSessionID = null;
        HasNotifiedRequester = null;
        _reservedUntil = DateTime.MinValue;
    }
}
