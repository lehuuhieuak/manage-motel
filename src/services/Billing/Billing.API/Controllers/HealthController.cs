using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Billing.API.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class HealthController : ControllerBase
    {
        [HttpGet("live")]
        public IActionResult GetLive()
        {
            return Ok(new
            {
                Status = "ok"
            });
        }

        [HttpGet("ready")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        public async Task<IActionResult> GetReady(
            [FromServices] HealthCheckService healthChecks,
            CancellationToken cancellationToken)
        {
            var report = await healthChecks
                .CheckHealthAsync(check => check.Name == "sql-server", cancellationToken);
            if (report.Status == HealthStatus.Healthy)
            {
                return Ok(new
                {
                    Status = "healthy"
                });
            }

            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "SQL Server unavailable");
        }
    }
}
