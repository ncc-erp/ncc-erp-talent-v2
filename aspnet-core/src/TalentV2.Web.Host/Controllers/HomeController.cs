using Microsoft.AspNetCore.Mvc;
using TalentV2.Controllers;

namespace TalentV2.Web.Host.Controllers
{
    public class HomeController : TalentV2ControllerBase
    {
        public IActionResult Index()
        {
            return Redirect("/swagger");
        }
    }
}
