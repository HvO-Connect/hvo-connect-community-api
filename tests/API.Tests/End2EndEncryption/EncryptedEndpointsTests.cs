using System.Reflection;
using API.Controllers;
using API.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace API.Tests.End2EndEncryption;

// Every endpoint must be encrypted, except the ones listed here. New endpoints fail until they are encrypted or added
// here.
public class EncryptedEndpointsTests
{
    private static readonly string[] s_plainEndpoints =
    [
        "AddressBookController.Export",
        "AddressBookController.GetAddressBook",
        "AddressBookController.GetVersion",
        "AddressBookController.Import",
        "AuthenticationController.Info",
        "BloodGasController.GetCatalog",
        "BrandingController.DeletePdfLogo",
        "BrandingController.GetPdfLogo",
        "BrandingController.UploadPdfLogo",
        "DeviceController.DeleteDevice",
        "DeviceController.GetE2eeStatus",
        "DeviceController.GetMyDevices",
        "DeviceController.GetPreKeyBundle",
        "DeviceController.GetPreKeyCount",
        "DeviceController.RegisterDevice",
        "DeviceController.ReplenishPreKeys",
        "ErrorReportController.CreateLogin",
        "MetadataController.ConfigureHiOrgStatus",
        "MetadataController.Connect",
        "MetadataController.ConnectWithManageGroup",
        "MetadataController.Get",
        "MetadataController.GetAppVersion",
        "MetadataController.Liveness",
        "PublicShareController.Download",
        "PublicShareController.Meta",
        "RegexController.Get",
        "VascularAccessController.GetCatalog",
    ];

    private static IEnumerable<MethodInfo> Endpoints() => typeof(ProtocolController).Assembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    private static bool IsEncrypted(MethodInfo method) =>
        (method.GetCustomAttribute<EncryptedRequestAttribute>()
         ?? method.DeclaringType!.GetCustomAttribute<EncryptedRequestAttribute>())?.Required == true;

    [Fact]
    public void OnlyListedEndpointsAreNotEncrypted()
    {
        var plain = Endpoints().Where(m => !IsEncrypted(m)).Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        Assert.Equal(s_plainEndpoints.Order(), plain.Distinct().Order());
    }
}
