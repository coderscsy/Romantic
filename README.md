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
