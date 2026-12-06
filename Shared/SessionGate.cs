namespace RF4Lens.Inventory;
// The host and BepInEx load different assemblies. Only a fresh local token crosses that boundary.
internal static class SessionGate
{
    const string Slot="community.privateliang.rf4lens.private-inventory.v1";
    static readonly object Gate=string.Intern(Slot);
    // OFCM's private-client acknowledgement is supplied by the existing offline launcher.
    // An explicit Lens opt-out still wins over the installed package's setting.
    internal static bool HostAllowed=>Environment.GetEnvironmentVariable("RF4_OFCM_PRIVATE_SERVER_ONLY")=="1" &&
        Environment.GetEnvironmentVariable("RF4_LENS_OFFLINE") is (null or "1");
    internal static void Set(bool eligible){lock(Gate)AppDomain.CurrentDomain.SetData(Slot,eligible&&HostAllowed?Guid.NewGuid().ToString("N"):null);}
    internal static string? Token {get{lock(Gate)return HostAllowed?AppDomain.CurrentDomain.GetData(Slot) as string:null;}}
    internal static bool Publish(string token,Action publish){lock(Gate){if(Token!=token)return false;publish();return true;}}
}
