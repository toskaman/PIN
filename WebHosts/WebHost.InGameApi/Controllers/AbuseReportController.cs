#nullable enable

using System;
using Microsoft.AspNetCore.Mvc;

namespace WebHost.InGameApi.Controllers;

[ApiController]
public class AbuseReportController : ControllerBase
{
    [Route("api/v1/abuse_reports")]
    [HttpPost]
    [Produces("application/json")]
    public object SubmitAbuseReport([FromBody] AbuseReportReq? req)
    {
        if (req != null)
        {
            try
            {
                var serverDataDir = System.IO.Path.Combine(System.AppContext.BaseDirectory, "ServerData");
                if (!System.IO.Directory.Exists(serverDataDir))
                {
                    serverDataDir = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "ServerData");
                }
                System.IO.Directory.CreateDirectory(serverDataDir);
                var filePath = System.IO.Path.Combine(serverDataDir, "abuse_reports.jsonl");

                var entry = new
                {
                    Timestamp = DateTime.UtcNow,
                    ReportedCharacter = req.ReportedCharacterName ?? string.Empty,
                    Reason = req.Reason ?? string.Empty,
                    ReporterIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
                };

                var line = System.Text.Json.JsonSerializer.Serialize(entry) + Environment.NewLine;
                System.IO.File.AppendAllText(filePath, line);
            }
            catch
            {
                // Fallback gracefully without breaking client flow
            }
        }

        return new { success = true };
    }

    [Route("api/v1/paxeast/submit_email")]
    [HttpPost]
    [Produces("application/json")]
    public object SubmitEmail([FromBody] object? req)
    {
        return new { success = true };
    }
}

public class AbuseReportReq
{
    public string? ReportedCharacterName { get; set; }
    public string? Reason { get; set; }
}
