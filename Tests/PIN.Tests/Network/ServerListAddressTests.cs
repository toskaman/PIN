using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Server;
using Xunit;

namespace PIN.Tests.Network;

public sealed class ServerListAddressTests
{
    [Theory]
    [InlineData("release.example:4402", "release.example:25000")]
    [InlineData("localhost:4402", "127.0.0.1:25000")]
    [InlineData("", "127.0.0.1:25000")]
    public void ServerListAdvertisesMatrixAddressForRequestHost(string requestHost, string expectedMatrixUrl)
    {
        var context = new DefaultHttpContext();
        if (!string.IsNullOrEmpty(requestHost))
        {
            context.Request.Host = new HostString(requestHost);
        }

        var controller = new ServerController
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };

        var response = controller.GetServerList();
        var zone = Assert.Single(response.ZoneList);

        Assert.Equal(expectedMatrixUrl, zone.MatrixUrl);
    }
}
