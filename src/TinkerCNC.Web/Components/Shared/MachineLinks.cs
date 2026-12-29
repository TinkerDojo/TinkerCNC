namespace TinkerCNC.Web.Components.Shared;

/// <summary>Where a machine's page is.</summary>
public static class MachineLinks
{
    public static string Of(string address) => "machine/" + Uri.EscapeDataString(address);
}
