#nullable enable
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
        return _relay.GetMessages(channel, since, limit);
    }

    [Route("chat/send")]
    [HttpPost]
    public object SendMessage([FromBody] RelayMessage msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Message))
        {
            return BadRequest(new { error = "Message cannot be empty" });
        }

        _relay.PushMessage(msg);
        return new { success = true, timestamp = msg.Timestamp };
    }
}