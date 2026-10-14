using System.Threading.Tasks;
using WebHost.OperatorApi.Exceptions;

namespace WebHost.OperatorApi.Capability;

public class CapabilityRepository : ICapabilityRepository
{
    public async Task<HostInformation> GetHostInformationAsync(string environment, int build, string host = "localhost")
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            host = "localhost";
        }

        return await Task.FromResult(new HostInformation
                                      {
                                          FrontendHost = $"http://{host}:4405",
                                          StoreHost = $"http://{host}:4406",
                                          ChatServer = $"http://{host}:4407",
                                          ReplayHost = $"http://{host}:4408/{environment}-{build}",
                                          WebHost = $"http://{host}:4409",
                                          MarketHost = $"http://{host}:4410",
                                          IngameHost = $"http://{host}:4403",
                                          ClientapiHost = $"http://{host}:4402",
                                          WebAssetHost = $"http://{host}:4401",
                                          WebAccountsHost = $"http://{host}:4404",
                                          RhsigscanHost = $"http://{host}:4411"
                                      });
    }

    public async Task<ProductInformation> GetProductInformationAsync(string productName)
    {
        if (productName != "Firefall_Beta")
        {
            throw new NotFoundException($"Product '{productName}' is unknown");
        }

        return await Task.FromResult(new ProductInformation { Build = "beta-1973", Environment = "production", Region = "NA", PatchLevel = 0 });
    }
}