using System;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Oracle.Models;

namespace WebHost.ClientApi.Oracle;

[ApiController]
public class OracleController : ControllerBase
{
    [Route("/api/v1/oracle/ticket")]
    [HttpPost]
    public OracleTicket GetOracleTicket()
    {
        var account = Services.AccountFilter.Current(HttpContext);
        string authenticatedTicket = null;
        if (Services.AccountStore.Shared.Strict)
        {
            if (account == null)
            {
                throw new UnauthorizedAccessException("An authenticated account is required for a login ticket.");
            }

            var directory = Services.TransactionBridgeClient.ServerDataDirectory
                ?? throw new InvalidOperationException("Login ticket storage is unavailable.");
            authenticatedTicket = Convert.ToBase64String(Shared.Common.Accounts.LoginGrants.IssueTicket(
                directory, account.Uid, HttpContext.Connection.RemoteIpAddress, DateTime.UtcNow));
        }

        var host = (Request != null && !string.IsNullOrWhiteSpace(Request.Host.Host)) ? Request.Host.Host : "127.0.0.1";
        var matrixHost = (host == "localhost") ? "127.0.0.1" : host;
        var scheme = Request?.Scheme == "https" ? "https" : "http";

        return new OracleTicket
               {
                   MatrixUrl = $"{matrixHost}:{Shared.Common.PublicPorts.Matrix()}",
                   
                   // Ticket = "UjX52MMObRnEtgZe1pjrRFS6iRz3t7aR69fgLdzwxJQumRt7mhpNqPkejXFT\nBf3H2a5bZI/zQhO4CvKj+Z5Jctk4yMU4mgPzHiN+FJb+CiKvcQGhjNqAskD3\nalZQkZ/N+v1dSC25DLGR0Ky/3V1fsw0Y2bh+xsAgoKg1BkIJHiltTW3spuVT\nUd8fo9oLG0UzhCWP/NNIfcGX+Ur/e7UYxoUCiwHhRH3673Q1TtCoociHwvpj\np4QExjp3Cd2LTolR00l8zYAvodMBPJyOuMf/BB8KDkoP8hnpNh8ZIpmxeWXr\ndZ2R5r8hSAIht3uNMZd/Wa3ewQgqwj/womRSCqhSOpdPFebbgI2TVnth7IA0\nZq4EvvI436cBOc1P1wVfvFW6EUebqCzfIxn63UYQWXc1+KnCjLh9r4l60xm3\n6Yes+7zJwS2r02UslF+QgpUuXJw4I4h7OK+YRrHnOFtiKOUnC3hJMUbY6yZA\nR6/ZdfvBLt9XlA==\n",
                   Ticket = authenticatedTicket ?? "UjX52MMObRnEtgZe1pjrRFS6iRz3t7aR69fgLdzwxJQumRt7mhpNqPkejXFTBf3H2a5bZI/zQhO4CvKj+Z5Jctk4yMU4mgPzHiN+FJb+CiKvcQGhjNqAskD3alZQkZ/N+v1dSC25DLGR0Ky/3V1fsw0Y2bh+xsAgoKg1BkIJHiltTW3spuVTUd8fo9oLG0UzhCWP/NNIfcGX+Ur/e7UYxoUCiwHhRH3673Q1TtCoociHwvpjp4QExjp3Cd2LTolR00l8zYAvodMBPJyOuMf/BB8KDkoP8hnpNh8ZIpmxeWXrdZ2R5r8hSAIht3uNMZd/Wa3ewQgqwj/womRSCqhSOpdPFebbgI2TVnth7IA0Zq4EvvI436cBOc1P1wVfvFW6EUebqCzfIxn63UYQWXc1+KnCjLh9r4l60xm36Yes+7zJwS2r02UslF+QgpUuXJw4I4h7OK+YRrHnOFtiKOUnC3hJMUbY6yZAR6/ZdfvBLt9XlA==",
                   Datacenter = host,
                   OperatorOverride = new OperatorOverride { IngameHost = $"{scheme}://{host}:4403", ClientapiHost = $"{scheme}://{host}:4402" },
                   SessionId = Guid.NewGuid(),
                   Hostname = host,
                   Country = "US"
               };
    }
}
