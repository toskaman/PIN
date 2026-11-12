using System.Threading.Tasks;
using WebHost.OperatorApi.Exceptions;

namespace WebHost.OperatorApi.Capability;

public class CapabilityRepository : ICapabilityRepository
{
    public async Task<HostInformation> GetHostInformationAsync(string environment, int build, string host = "localhost", string scheme = "http")
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            host = "localhost";
        }

        return await Task.FromResult(new HostInformation
                                      {
                                          FrontendHost = $"{scheme}://{host}:4405",
                                          StoreHost = $"{scheme}://{host}:4406",
                                          ChatServer = $"{scheme}://{host}:4407",
                                          ReplayHost = $"{scheme}://{host}:4408/{environment}-{build}",
                                          WebHost = $"{scheme}://{host}:4409",
                                          MarketHost = $"{scheme}://{host}:4410",
                                          IngameHost = $"{scheme}://{host}:4403",
                                          ClientapiHost = $"{scheme}://{host}:4402",
                                          WebAssetHost = $"{scheme}://{host}:4401",
                                          WebAccountsHost = $"{scheme}://{host}:4404",
                                          RhsigscanHost = $"{scheme}://{host}:4411"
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
