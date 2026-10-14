using Microsoft.AspNetCore.Mvc;

namespace WebHost.InGameApi.Controllers;

/// <summary>QA 2026-10-09: the in-game pages (login_alerts, panelmanager) link this stylesheet; it was a 404 on every
/// login. The frames are invisible overlays, so the sheet only keeps them transparent like the original.</summary>
[ApiController]
public class InGameAssetsController : ControllerBase
{
    [HttpGet]
    [Route("assets/in-game/{file}.css")]
    public ContentResult Stylesheet(string file)
        => Content("html,body{margin:0;padding:0;background:transparent;overflow:hidden;color:#fff;font-family:Arial,Helvetica,sans-serif;}", "text/css; charset=utf-8");
}
