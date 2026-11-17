using Microsoft.AspNetCore.Mvc;
using ElmoSimulator.SDKServer.Models;

namespace ElmoSimulator.SDKServer.Controllers
{
    [ApiController]
    [Route("/index")]
    public class IndexController : ControllerBase
    {
        [HttpPost]
        public IResult PostIndex()
        {
            IndexDto response = new()
            {
                Code = 0,
                Msg = string.Empty,
            };

            return Results.Json(response);
        }
    }
}
