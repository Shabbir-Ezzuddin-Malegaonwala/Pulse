using Microsoft.AspNetCore.Mvc.ModelBinding;
using Pulse.Web.Management;

namespace Pulse.Web.Controllers;

public static class ModelStateReporting
{
    public static bool Report(this ModelStateDictionary modelState, SaveResult result)
    {
        foreach (var error in result.Errors)
        {
            modelState.AddModelError(error.Field, error.Message);
        }

        return result.Succeeded;
    }
}
