using Microsoft.AspNetCore.Mvc;
using ElmoSimulator.SDKServer.Models;

namespace ElmoSimulator.SDKServer.Controllers
{
    [ApiController]
    [Route("/dig_bak")]
    public class DigBakController : ControllerBase
    {
        [HttpPost]
        public IResult PostDigBak()
        {
            DigBakDto response = new()
            {
                Code = 0,
                Message = "OK",
                Data = new DigBakDto.DataDto
                {
                    Data = string.Empty,
                    Res = "success",
                },
            };

            return Results.Json(response);
        }
    }
}
