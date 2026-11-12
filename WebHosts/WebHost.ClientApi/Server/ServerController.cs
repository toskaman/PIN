using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Server.Models;

namespace WebHost.ClientApi.Server;

[ApiController]
public class ServerController : ControllerBase
{
    [Route("api/v1/server/list")]
    [HttpPost]
    [HttpGet]
    [Produces("application/json")]
    public ServerList GetServerList()
    {
        var requestHost = Request?.Host.Host;
        var matrixHost = string.IsNullOrWhiteSpace(requestHost) || string.Equals(requestHost, "localhost", StringComparison.OrdinalIgnoreCase)
            ? "127.0.0.1"
            : requestHost;

        return new ServerList
        {
            ZoneList = new List<ZoneInfo>
            {
                new ZoneInfo
                {
                    ZoneName = "Copacabana Beta",
                    MatrixUrl = $"{matrixHost}:{Shared.Common.PublicPorts.Matrix()}",
                    Match = 0,
                    Revision = 0,
                    ProtocolVersion = 0,
                    Owner = "Red 5",
                    Players = 1
                }
            }
        };
    }
}
