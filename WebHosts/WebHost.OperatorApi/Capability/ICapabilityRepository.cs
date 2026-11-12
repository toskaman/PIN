using System.Threading.Tasks;

namespace WebHost.OperatorApi.Capability;

public interface ICapabilityRepository
{
    Task<HostInformation> GetHostInformationAsync(string environment, int build, string host = "localhost", string scheme = "http");
    Task<ProductInformation> GetProductInformationAsync(string productName);
}
