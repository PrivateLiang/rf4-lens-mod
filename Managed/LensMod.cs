using Rf4.Ofcm.Api;
using System.Text.Json;

namespace RF4Lens;

public sealed class LensMod : Rf4ModBase
{
    private IDisposable? registration;
    private bool installedForOfflineUse;
    static bool PackageEnabled(IModContext context) =>
        context.Settings.TryGetValue("offlineWorkbench", out var value) && value == "true";
    public override void OnLoad(IModContext context)
    {
        Inventory.SessionGate.Set(false);
        installedForOfflineUse = PackageEnabled(context);
        registration?.Dispose();
        registration = context.Chat.Register("lens", cmd => Capture(context, cmd, Excerpt.LocalFile),
            description: "查看离线客户端中的类型或场景名称", usage: "!lens 类型名 或 !lens --scene");
    }
    public override void OnSessionStarted(ISessionContext session)=>Inventory.SessionGate.Set(installedForOfflineUse && session.IsPrivateServer);
    public override void OnSessionEnded(ISessionContext session)=>Inventory.SessionGate.Set(false);
    public override void OnShutdown() { Inventory.SessionGate.Set(false);registration?.Dispose(); registration = null; }

    internal static ChatCommandResult Capture(IModContext ctx, ChatCommandContext cmd, string dest)
    {
        static ChatCommandResult Say(string s) => ChatCommandResult.HandledLocal(s);
        if (!Inventory.SessionGate.HostAllowed || !PackageEnabled(ctx) || cmd.Session?.IsPrivateServer != true)
            return Say("未采集。仅在已隔离的单机客户端、进入本地会话并启用 Lens 后可用。");
        string q = string.Join(" ", cmd.Arguments).Trim();
        if (q.Length < 2 || q.Length > 180 || q.Any(char.IsControl))
            return Say("用法：!lens 类型名（至少两个字符），或 !lens --scene。");
        try
        {
            Excerpt shot;
            if (q == "--scene")
            {
                if (!ctx.Game.TryGetScene(out var scene) || scene == null)
                    return Say("当前场景不可读；没有生成新摘录。");
                shot = new(1, "ofcm-scene", DateTimeOffset.UtcNow, q, scene.Name, Array.Empty<string>(),
                    false, null, null, Array.Empty<Entry>(), false);
            }
            else
            {
                var api = ctx.Interop;
                if (!api.IsAvailable) return Say("类型接口不可用；请检查本地 interop。");
                var hits = api.FindTypes(q, Excerpt.MaxMatches+1, includeUnity: false);
                var exact = hits.FirstOrDefault(t => t.FullName.Equals(q, StringComparison.Ordinal));
                if (exact == null && hits.Count > Excerpt.MaxMatches)
                {
                    var candidate = api.GetType(q);
                    if (candidate?.AssemblyName == "Assembly-CSharp" && candidate.FullName == q) exact = candidate;
                }
                var names = hits.Select(t => t.FullName).Distinct(StringComparer.Ordinal).ToArray();
                // Never pick one of several same-name hits just because the host returned it first.
                var type = exact ?? (hits.Count == 1 ? hits[0] : null);
                if (type == null && names.Length == 0) return Say("没有匹配类型。请换一个名字；没有生成新摘录。");
                var entries = type == null ? Array.Empty<GameMemberDescriptor>() : api.GetMembers(type.FullName).ToArray();
                shot = new(1, "ofcm-type", DateTimeOffset.UtcNow, q, null, names.Take(Excerpt.MaxMatches).ToArray(),
                    hits.Count > Excerpt.MaxMatches, type?.FullName, type?.AssemblyName,
                    entries.Take(Excerpt.MaxMembers).Select(m => new Entry(m.Name,m.Kind.ToString(),m.MemberType,m.IsStatic,m.ParameterCount)).ToArray(),
                    entries.Length > Excerpt.MaxMembers);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var tmp = Path.Combine(Path.GetDirectoryName(dest)!, Path.GetRandomFileName());
            try
            {
                var bytes=JsonSerializer.SerializeToUtf8Bytes(shot);
                if (bytes.Length > 1024*1024) return Say("摘录超过大小上限；请缩小查询。");
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, dest, true);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            return Say("已生成本地摘录。请在 RF4 Lens 点「读取实机摘录」。");
        }
        catch (Exception) { return Say("读取或保存失败；上一次成功的摘录仍可查看。"); }
    }
}
