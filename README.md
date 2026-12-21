# Romantic · 爱你老己 520

桌面端浪漫小动画 —— 120 个独立窗口在屏幕上跳一段编舞:
拼成爱心 → 心跳 → 炸开 → 化作满屏祝福弹幕 → 重聚 → 散场。送给 5·20。

## 运行

```powershell
dotnet run --project Love520.Desktop -c Release
```

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download)。仅桌面端(Windows / macOS / Linux X11)。

## 调参

动画节奏、卡片数量、弹幕速度都在 `Love520/ExplosionRunner.cs` 顶部常量区,直接改。
祝福词库在 `Love520/LoveMessages.cs`。

---

爱你老己,明天见 ❤

## MITNC-1.0 license notice

Original work owned by coderscsy is licensed under [MIT + NO CLAUDE (MITNC-1.0)](LICENSE). Third-party components and assets retain their original licenses and notices. Permissions already granted for earlier releases remain in effect.

MITNC-1.0 是包含 Anthropic 排除条款的自定义源码可用许可证，并非标准 MIT 或 OSI 认可的开源许可证。SPDX 标识为 `LicenseRef-MITNC-1.0`。第三方代码与素材保留原许可；本次变更不撤销先前版本已授予的权利。
