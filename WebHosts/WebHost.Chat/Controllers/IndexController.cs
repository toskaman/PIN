#nullable enable
using System;
using System.Linq;
using Microsoft.AspNetCore.Mvc;

namespace WebHost.Chat.Controllers;

[ApiController]
public class IndexController : ControllerBase
{
    private readonly ChatRelayService _relay;

    public IndexController(ChatRelayService relay)
    {
        _relay = relay;
    }

    [Route("")]
    [HttpGet]
    public object Test()
    {
        return new { test = true, status = "online" };
    }

    [Route("chat/status")]
    [Route("chatserver/status")]
    [HttpGet]
    public object Status()
    {
        var channels = _relay.GetChannels().Select(c => new
        {
            channel = c,
            bufferedMessages = _relay.GetMessageCount(c)
        });

        return new
        {
            status = "online",
            channels
        };
    }

    [Route("chat/channels")]
    [HttpGet]
    public object GetChannels()
    {
        return _relay.GetChannels();
    }

    [Route("chat/messages")]
    [HttpGet]
    public object GetMessages([FromQuery] string channel = "zone", [FromQuery] long since = 0, [FromQuery] int limit = 50)
    {
        if (!IsLocalRequest())
        {
            return StatusCode(403, new { error = "The chat relay is restricted to local server processes." });
        }

        return _relay.GetMessages(channel, since, Math.Clamp(limit, 1, 200));
    }

    [Route("chat/send")]
    [HttpPost]
    public object SendMessage([FromBody] RelayMessage msg)
    {
        // Release 2026-10-03: the relay is unauthenticated and trusts SenderName/SenderId, so only processes on this
        // machine may use it (anyone could otherwise post as any player and read squad/army channels).
        if (!IsLocalRequest())
        {
            return StatusCode(403, new { error = "The chat relay is restricted to local server processes." });
        }

        if (msg == null || string.IsNullOrWhiteSpace(msg.Message) || msg.Message.Length > 1024)
        {
            return BadRequest(new { error = "Message cannot be empty" });
        }

        _relay.PushMessage(msg);
        return new { success = true, timestamp = msg.Timestamp };
    }

    /// <summary>True for loopback callers. A reverse proxy must not forward these routes.</summary>
    public static bool IsLocalRequest(System.Net.IPAddress? remote)
        => remote != null && System.Net.IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote);

    private bool IsLocalRequest() => IsLocalRequest(HttpContext?.Connection?.RemoteIpAddress);
}