using System.Threading.Tasks;
using WebHost.OperatorApi.Exceptions;

namespace WebHost.OperatorApi.Capability;

public class CapabilityRepository : ICapabilityRepository
{
    public async Task<HostInformation> GetHostInformationAsync(string environment, int build)
    {
        return await Task.FromResult(new HostInformation
                                      {
                                          FrontendHost = "http://localhost:4405",
                                          StoreHost = "http://localhost:4406",
                                          ChatServer = "http://localhost:4407",
                                          ReplayHost = $"http://localhost:4408/{environment}-{build}",
                                          WebHost = "http://localhost:4409",
                                          MarketHost = "http://localhost:4410",
                                          IngameHost = "http://localhost:4403",
                                          ClientapiHost = "http://localhost:4402",
                                          WebAssetHost = "http://localhost:4401",
                                          WebAccountsHost = "http://localhost:4404",
                                          RhsigscanHost = "http://localhost:4411"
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