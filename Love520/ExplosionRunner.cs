using System;
using System.Collections.Generic;
using Avalonia.Input;
using Avalonia.Threading;
using Love520.Views;

namespace Love520;

/// <summary>
/// 六阶段编舞(总时长 ~12.8s,仅桌面端可用):
///   1. Forming   —— Back Ease-Out 从屏外 Q 弹冲入心形目标(NoteCount 张便利贴)
///   2. Holding   —— 心形定格 + 2Hz 心跳脉动(以屏幕中心辐射缩放 ±5%)
///   3. Chaos     —— 高频 reshuffle 满屏乱跳,带 ±18° 歪斜
///   4. Drifting  —— 花瓣模式(自转 + 摇摆下落 + 透明度淡出) ⇄ 弹幕模式(横向飞过 + lane 防重叠);
///                   入场即随机 InstantDanmakuCount 张直转弹幕保证密度;
///                   花瓣触底则单独转弹幕,无限循环至 DanmakuTotalSec
///   5. Regather  —— 弹幕 ease-out 回流到原始心形位置 + 角度归零,然后定格 RegatherHoldSec
///   6. Dissipate —— 整颗心从屏幕中心向外辐射爆开 + 透明度淡到 0,完场退出
///
/// 多窗口动画依赖 OS 级窗口定位,只有 Classic Desktop 生命周期才会启动这个类。
/// 颜色:心形按 Y 坐标走"热恋色"渐变(深红→玫瑰金→樱花粉);弹幕用 LoveMessages.StripColors 随机调色板。
/// </summary>
public sealed class ExplosionRunner
{
    private const int NoteCount = 120;
    private const int FpsTickMs = 33;        // ~30fps
    private const double Dt = 0.033;

    private const double FormingDurationSec = 1.4;
    private const double HoldingDurationSec = 0.8;
    private const double ChaosDurationSec = 0.8;
    private const double ChaosShufflePeriod = 0.25;

    private const double NoteW = 210;   // 窗口外尺寸(含旋转 padding)
    private const double NoteH = 140;
    private const double HeartScale = 19;

    private enum Phase { Forming, Holding, Chaos, Drifting, Regather, Dissipate }

    private readonly Random _rng = new();
    private readonly List<NoteState> _notes = new();
    private DispatcherTimer? _timer;
    private Phase _phase = Phase.Forming;
    private double _phaseTime;
    private double _nextShuffleAt;

    // 弹幕 lane 分配系统(避免 Y 方向叠在一起)
    private double _gameTime;
    private int _laneCount;
    private double _laneSpacing;
    private double[]? _laneAvailableAt;
    private const double DanmakuTotalSec = 8;
    private const double RegatherDurationSec = 0.7;  // 弹幕→心形快速重聚
    private const double RegatherHoldSec = 0.4;      // 心形定格停留
    private const double DissipateDurationSec = 0.7; // 心形快速向外散开
    private const int InstantDanmakuCount = 20;      // Drifting 一开始立即转弹幕的卡数

    private double _cx, _cy;
    private double _wallLeft, _wallRight, _floorY, _ceilY;
    private double _screenW, _screenH;
    private int _screenOriginX, _screenOriginY;

    private sealed class NoteState
    {
        public required LoveNoteWindow Window;
        public double X, Y;
        public double StartX, StartY;       // 阶段起点(可复用)
        public double TargetX, TargetY;     // 阶段目标(可复用)
        public double HeartX, HeartY;       // 心形原始坐标(结尾重聚用)
        public double DriftVy;              // 飘落垂直速度
        public double SwayFreq;             // 摇摆频率(rad/s)
        public double SwayAmp;              // 摇摆幅度(px)
        public double SwayPhase;            // 摇摆初相
        public double SwayBaseX;            // 摇摆中心 X
        public double DriftStartY;          // 飘落起始 Y
        public double Angle;                // 当前旋转角度(度)
        public double SpinSpeed;            // 旋转角速度(度/秒)
        public double ChaosAngle;           // Chaos 阶段的歪斜角(度)
        public double LastAppliedX = double.NaN;
        public double LastAppliedY = double.NaN;
        public double LastAppliedAngle = double.NaN;
        public bool Dead;
        /// <summary>true 表示已经从花瓣转成横向弹幕。</summary>
        public bool IsDanmaku;
    }

    public void Start()
    {
        var probe = new LoveNoteWindow();
        probe.SetContent(PickMsg(), PickColor());
        probe.MoveTo(-3000, -3000);
        probe.Show();

        var screen = probe.Screens.Primary
                     ?? (probe.Screens.All.Count > 0 ? probe.Screens.All[0] : null);
        if (screen == null) { probe.Close(); return; }

        var bounds = screen.WorkingArea;   // 排除任务栏,避免弹幕被遮挡
        _screenOriginX = bounds.X;
        _screenOriginY = bounds.Y;
        _screenW = bounds.Width;
        _screenH = bounds.Height;
        _cx = bounds.X + bounds.Width / 2.0;
        _cy = bounds.Y + bounds.Height / 2.0;
        _wallLeft = bounds.X;
        _wallRight = bounds.X + bounds.Width - NoteW;
        _ceilY = bounds.Y;
        _floorY = bounds.Y + bounds.Height - NoteH;

        var heart = HeartPoints(NoteCount, HeartScale);

        // 按心形 Y 计算调色板:顶端粉,中段黄,底端蓝紫
        double yMin = double.MaxValue, yMax = double.MinValue;
        for (int i = 0; i < heart.Length; i++)
        {
            if (heart[i].Item2 < yMin) yMin = heart[i].Item2;
            if (heart[i].Item2 > yMax) yMax = heart[i].Item2;
        }
        double yRange = Math.Max(1e-6, yMax - yMin);
        Avalonia.Media.Color ColorAt(int i)
            => LoveMessages.GradientColorByT((heart[i].Item2 - yMin) / yRange);

        probe.SetContent(PickMsg(), ColorAt(0));
        _notes.Add(BuildNote(probe, heart[0]));
        for (int i = 1; i < NoteCount; i++)
        {
            var w = new LoveNoteWindow();
            w.SetContent(PickMsg(), ColorAt(i));
            w.Show();
            _notes.Add(BuildNote(w, heart[i]));
        }

        EnterForming();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FpsTickMs) };
        _timer.Tick += Tick;
        _timer.Start();
    }

    // ============== 构造 ==============

    private NoteState BuildNote(LoveNoteWindow w, (double x, double y) heartTarget)
    {
        // 起点:屏外随机一个方向
        double angle = _rng.NextDouble() * Math.PI * 2;
        double r = Math.Max(_screenW, _screenH) * 0.7;
        double sx = _cx + Math.Cos(angle) * r;
        double sy = _cy + Math.Sin(angle) * r;
        w.MoveTo(sx, sy);

        double heartX = _cx + heartTarget.x - NoteW / 2;
        double heartY = _cy + heartTarget.y - NoteH / 2;
        var state = new NoteState
        {
            Window = w,
            X = sx, Y = sy,
            StartX = sx, StartY = sy,
            TargetX = heartX, TargetY = heartY,
            HeartX = heartX, HeartY = heartY,
        };
        w.PointerPressed += (_, _) => Kill(state);
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) CloseAll(); };
        return state;
    }

    // ============== Tick ==============

    private void Tick(object? sender, EventArgs e)
    {
        _phaseTime += Dt;
        _gameTime += Dt;

        switch (_phase)
        {
            case Phase.Forming:
                StepForming();
                if (_phaseTime >= FormingDurationSec) EnterHolding();
                break;

            case Phase.Holding:
                StepHolding();
                if (_phaseTime >= HoldingDurationSec) EnterChaos();
                break;

            case Phase.Chaos:
                StepChaos();
                if (_phaseTime >= ChaosDurationSec) EnterDrifting();
                break;

            case Phase.Drifting:
                StepDrifting();
                if (_phaseTime >= DanmakuTotalSec) EnterRegather();
                break;

            case Phase.Regather:
                StepRegather();
                if (_phaseTime >= RegatherDurationSec + RegatherHoldSec) EnterDissipate();
                break;

            case Phase.Dissipate:
                StepDissipate();
                if (_phaseTime >= DissipateDurationSec) CloseAll();
                break;
        }
    }

    // ============== Forming ==============

    private void EnterForming()
    {
        _phase = Phase.Forming;
        _phaseTime = 0;
    }

    private void StepForming()
    {
        double t = Math.Min(1.0, _phaseTime / FormingDurationSec);
        // Back Ease-Out: 冲过头再弹回,产生果冻感
        const double c1 = 1.70158;
        const double c3 = c1 + 1;
        double k = 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);

        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.X = n.StartX + (n.TargetX - n.StartX) * k;
            n.Y = n.StartY + (n.TargetY - n.StartY) * k;
        }
        ApplyPositions();
    }

    // ============== Holding (心跳) ==============

    private void EnterHolding()
    {
        _phase = Phase.Holding;
        _phaseTime = 0;
        // 强制到位
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.X = n.TargetX;
            n.Y = n.TargetY;
        }
        ApplyPositions();
    }

    /// <summary>整颗心以屏幕中心为锚点呼吸缩放,~2Hz,幅度 ±5%。</summary>
    private void StepHolding()
    {
        double pulse = 1.0 + 0.05 * Math.Sin(_phaseTime * Math.PI * 4);
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.X = _cx + (n.TargetX - _cx) * pulse;
            n.Y = _cy + (n.TargetY - _cy) * pulse;
        }
        ApplyPositions();
    }

    // ============== Chaos ==============

    private void EnterChaos()
    {
        _phase = Phase.Chaos;
        _phaseTime = 0;
        _nextShuffleAt = 0;
    }

    private void StepChaos()
    {
        if (_phaseTime >= _nextShuffleAt)
        {
            ShuffleAll();
            _nextShuffleAt = _phaseTime + ChaosShufflePeriod;
        }

        // 短暂的 ease 过渡到新位置 + 角度同步过渡
        double sinceShuffle = _phaseTime - (_nextShuffleAt - ChaosShufflePeriod);
        double t = Math.Min(1.0, sinceShuffle / 0.18);        // 0.18s 内到位
        double k = 1 - Math.Pow(1 - t, 2);

        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.X = n.StartX + (n.TargetX - n.StartX) * k;
            n.Y = n.StartY + (n.TargetY - n.StartY) * k;
            n.Angle = n.ChaosAngle * k;
        }
        ApplyPositions();
    }

    private void ShuffleAll()
    {
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.StartX = n.X;
            n.StartY = n.Y;
            n.TargetX = _screenOriginX + _rng.NextDouble() * (_screenW - NoteW);
            n.TargetY = _screenOriginY + _rng.NextDouble() * (_screenH - NoteH);
            // 每次 reshuffle 时随机歪斜 ±18°,贴出便利贴的乱贴感
            n.ChaosAngle = (_rng.NextDouble() - 0.5) * 36;
        }
    }

    // ============== Drifting (花瓣飘落) ==============

    private void EnterDrifting()
    {
        _phase = Phase.Drifting;
        _phaseTime = 0;
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.SwayBaseX = n.X;
            n.DriftStartY = n.Y;
            n.DriftVy = 35 + _rng.NextDouble() * 55;       // 35~90 px/s
            n.SwayFreq = (0.6 + _rng.NextDouble() * 1.2) * 2 * Math.PI; // 0.6~1.8 Hz
            n.SwayAmp = 18 + _rng.NextDouble() * 60;       // 18~78 px
            n.SwayPhase = _rng.NextDouble() * 2 * Math.PI;
            n.SpinSpeed = (_rng.NextDouble() - 0.5) * 180; // 自转 ±90°/s
        }

        // 随机挑 20 张立刻转弹幕,初始 X 撒在全屏,保证开场就有密度
        int pick = Math.Min(InstantDanmakuCount, _notes.Count);
        var idx = new List<int>(_notes.Count);
        for (int i = 0; i < _notes.Count; i++) idx.Add(i);
        for (int i = 0; i < pick; i++)
        {
            int j = i + _rng.Next(idx.Count - i);
            (idx[i], idx[j]) = (idx[j], idx[i]);
            var n = _notes[idx[i]];
            if (n.Dead) continue;
            n.IsDanmaku = true;
            ResetDanmakuState(n);
            n.X = _wallLeft + _rng.NextDouble() * _screenW;
        }
    }

    private void StepDrifting()
    {
        double tt = _phaseTime;
        double fadeAlpha = Math.Max(0, 1 - tt / 2.0);   // 落叶 2 秒内透明度归零(原来 5 秒)

        foreach (var n in _notes)
        {
            if (n.Dead) continue;

            if (!n.IsDanmaku)
            {
                // —— 花瓣模式:边落边自转
                n.X = n.SwayBaseX + Math.Sin(tt * n.SwayFreq + n.SwayPhase) * n.SwayAmp;
                n.Y = n.DriftStartY + n.DriftVy * tt;
                n.Angle += n.SpinSpeed * Dt;
                if (n.Angle > 25) { n.Angle = 25; n.SpinSpeed = -Math.Abs(n.SpinSpeed); }
                if (n.Angle < -25) { n.Angle = -25; n.SpinSpeed = Math.Abs(n.SpinSpeed); }
                try { n.Window.Opacity = fadeAlpha; } catch { /* ignore */ }

                // 触底 → 个体单独转弹幕,从右边重生
                if (n.Y > _floorY + 20)
                {
                    n.IsDanmaku = true;
                    ResetDanmakuState(n);
                }
            }
            else
            {
                // —— 弹幕模式:水平左飞,出左边再从右重生(无限循环到 DanmakuTotalSec)
                n.X -= n.DriftVy * Dt;
                n.Angle = 0;
                try { n.Window.Opacity = 0.85; } catch { /* ignore */ }

                if (n.X < _wallLeft - NoteW)
                {
                    ResetDanmakuState(n);
                }
            }
        }
        ApplyPositions();
    }

    // ============== 弹幕重生(单个 NoteState 复活成横向弹幕) ==============

    private void EnsureLanes()
    {
        if (_laneAvailableAt != null) return;
        _laneCount = Math.Max(5, (int)((_screenH - NoteH) / (NoteH * 1.05)));
        _laneSpacing = (_screenH - NoteH) / Math.Max(1, _laneCount - 1);
        _laneAvailableAt = new double[_laneCount];
    }

    private int PickLane(double speed)
    {
        EnsureLanes();
        int start = _rng.Next(_laneCount);
        int chosen = -1;
        for (int k = 0; k < _laneCount; k++)
        {
            int probe = (start + k) % _laneCount;
            if (_gameTime >= _laneAvailableAt![probe]) { chosen = probe; break; }
        }
        if (chosen < 0) chosen = _rng.Next(_laneCount);   // 极端情况:全占用 → 随便挑
        // 这条 lane 在(NoteW + 间距 40)/速度 秒内不允许再生
        _laneAvailableAt![chosen] = _gameTime + (NoteW + 40) / speed;
        return chosen;
    }

    private void ResetDanmakuState(NoteState n)
    {
        n.DriftVy = 400 + _rng.NextDouble() * 300;               // 400~700 px/s,看得清
        int lane = PickLane(n.DriftVy);

        n.X = _wallRight + _rng.NextDouble() * 40;               // 几乎贴着右边重生
        n.Y = _ceilY + lane * _laneSpacing;                       // lane 系统分配 Y,避免重叠
        n.Angle = 0;
        n.SpinSpeed = 0;
        n.LastAppliedX = double.NaN;
        n.LastAppliedY = double.NaN;
        n.LastAppliedAngle = double.NaN;

        string msg = LoveMessages.Texts[_rng.Next(LoveMessages.Texts.Length)] + " ❤";
        n.Window.SetContent(msg, PickColor());
    }

    // ============== Regather(弹幕回流,重聚成心形) ==============

    private void EnterRegather()
    {
        _phase = Phase.Regather;
        _phaseTime = 0;
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.StartX = n.X;
            n.StartY = n.Y;
            n.TargetX = n.HeartX;
            n.TargetY = n.HeartY;
            n.IsDanmaku = false;   // 退出弹幕模式
            try { n.Window.Opacity = 1.0; } catch { /* ignore */ }
        }
    }

    private void StepRegather()
    {
        double t = Math.Min(1.0, _phaseTime / RegatherDurationSec);
        double k = 1 - Math.Pow(1 - t, 3);  // ease-out cubic
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.X = n.StartX + (n.TargetX - n.StartX) * k;
            n.Y = n.StartY + (n.TargetY - n.StartY) * k;
            n.Angle *= 1 - k;   // 角度也回正到 0
        }
        ApplyPositions();
    }

    // ============== Dissipate(心形向外辐射 + 整体淡出) ==============

    private void EnterDissipate()
    {
        _phase = Phase.Dissipate;
        _phaseTime = 0;
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.StartX = n.X;
            n.StartY = n.Y;

            // 从屏幕中心向外的单位向量
            double dx = n.X + NoteW / 2 - _cx;
            double dy = n.Y + NoteH / 2 - _cy;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1)
            {
                dx = _rng.NextDouble() - 0.5;
                dy = _rng.NextDouble() - 0.5;
                len = Math.Sqrt(dx * dx + dy * dy);
            }
            double far = 500 + _rng.NextDouble() * 400;  // 500~900 像素向外
            n.TargetX = n.X + dx / len * far;
            n.TargetY = n.Y + dy / len * far;

            n.SpinSpeed = (_rng.NextDouble() - 0.5) * 160;  // 边消散边轻转
        }
    }

    private void StepDissipate()
    {
        double t = Math.Min(1.0, _phaseTime / DissipateDurationSec);
        double k = t * t;                    // ease-in:开始慢,后面加速飞散
        double alpha = Math.Max(0, 1 - t);
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            n.X = n.StartX + (n.TargetX - n.StartX) * k;
            n.Y = n.StartY + (n.TargetY - n.StartY) * k;
            n.Angle += n.SpinSpeed * Dt;
            if (n.Angle > 25) { n.Angle = 25; n.SpinSpeed = -Math.Abs(n.SpinSpeed); }
            if (n.Angle < -25) { n.Angle = -25; n.SpinSpeed = Math.Abs(n.SpinSpeed); }
            try { n.Window.Opacity = alpha; } catch { /* ignore */ }
        }
        ApplyPositions();
    }

    // ============== 通用 ==============

    private void ApplyPositions()
    {
        foreach (var n in _notes)
        {
            if (n.Dead) continue;
            bool posChanged = double.IsNaN(n.LastAppliedX)
                              || Math.Abs(n.X - n.LastAppliedX) >= 1
                              || Math.Abs(n.Y - n.LastAppliedY) >= 1;
            bool angChanged = double.IsNaN(n.LastAppliedAngle)
                              || Math.Abs(n.Angle - n.LastAppliedAngle) >= 0.5;

            if (posChanged)
            {
                n.Window.MoveTo(n.X, n.Y);
                n.LastAppliedX = n.X;
                n.LastAppliedY = n.Y;
            }
            if (angChanged)
            {
                n.Window.SetRotation(n.Angle);
                n.LastAppliedAngle = n.Angle;
            }
        }
    }

    private static (double, double)[] HeartPoints(int n, double scale)
    {
        var pts = new (double, double)[n];
        for (int i = 0; i < n; i++)
        {
            double t = 2 * Math.PI * i / n;
            double x = 16 * Math.Pow(Math.Sin(t), 3);
            double y = -(13 * Math.Cos(t) - 5 * Math.Cos(2 * t)
                       - 2 * Math.Cos(3 * t) - Math.Cos(4 * t));
            pts[i] = (x * scale, y * scale);
        }
        var rng = new Random(20260520);
        for (int i = n - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (pts[i], pts[j]) = (pts[j], pts[i]);
        }
        return pts;
    }

    private string PickMsg() => LoveMessages.Texts[_rng.Next(LoveMessages.Texts.Length)];
    private Avalonia.Media.Color PickColor() => LoveMessages.StripColors[_rng.Next(LoveMessages.StripColors.Length)];

    private void Kill(NoteState n)
    {
        n.Dead = true;
        try { n.Window.Close(); } catch { }
    }

    public void CloseAll()
    {
        _timer?.Stop();
        foreach (var n in _notes)
        {
            n.Dead = true;
            try { n.Window.Close(); } catch { }
        }
    }
}
