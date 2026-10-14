#nullable enable

using System;
using Microsoft.AspNetCore.Mvc;

namespace WebHost.ClientApi.Controllers;

[ApiController]
public class GiftNotificationController : ControllerBase
{
    [Route("api/v4/gift_notifications/{targetId}")]
    [HttpGet]
    [Produces("application/json")]
    public object GetGiftNotifications(string targetId)
    {
        return Array.Empty<object>();
    }
}
