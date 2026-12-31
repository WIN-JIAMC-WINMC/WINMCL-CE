namespace Winmc.Core;

/// <summary>本服信息：启动器的默认目标服务器。</summary>
public static class ServerInfo
{
    // WINMC 没有 SRV 记录，这里是真实地址 + 端口，必须带端口直连。
    public const string Host = "b4.tudouai.cn";
    public const int Port = 30010;

    /// <summary>用于 --quickPlayMultiplayer 和界面展示的地址。</summary>
    public static string Address => Port > 0 ? $"{Host}:{Port}" : Host;

    /// <summary>
    /// 实际生效的默认服务器：用户在「设置 → WINMC 账号」里填过自定义默认服
    /// （或从云端同步到）时优先用它，否则回落到内置地址。
    /// </summary>
    public static string EffectiveAddress
    {
        get
        {
            var custom = App.Config?.DefaultServer;
            return string.IsNullOrWhiteSpace(custom) ? Address : custom.Trim();
        }
    }
}