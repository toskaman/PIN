using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using WebHost.OperatorApi.Capability;

namespace WebHost.OperatorApi.Controllers;

[ApiController]
public class CapabilityController : ControllerBase
{
    private readonly ICapabilityRepository _capabilityRepository;
    private readonly ILogger<CapabilityController> _logger;

    public CapabilityController(ILogger<CapabilityController> logger,
                                ICapabilityRepository capabilityRepository)
    {
        _logger = logger;
        _capabilityRepository = capabilityRepository;
    }

    [HttpGet]
    [Route("check")]
    public async Task<HostInformation> CheckAsync(string environment, int build)
    {
        var host = (Request != null && !string.IsNullOrWhiteSpace(Request.Host.Host)) ? Request.Host.Host : "localhost";
        var scheme = Request?.Scheme == "https" ? "https" : "http";
        return await _capabilityRepository.GetHostInformationAsync(environment, build, host, scheme);
    }

    [HttpGet]
    [Route("api/v1/products/{productName}")]
    public async Task<ProductInformation> Products(string productName)
    {
        return await _capabilityRepository.GetProductInformationAsync(productName);
    }
}
