using System.Diagnostics;

namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunDesktopBankChecks(Action<bool, string> check)
    {
        var owner = new IntPtr(9001);
        ShellEdge Label(long id, int left, int top, int width = 112) => new(id, owner,
            new Rectangle(left, top, width, 40), new Rectangle(0, 0, 900, 700), SurfaceKind.Icon, false);
        var a = Label(-9101, 0, 160); var b = Label(-9102, 114, 160);
        var merged = DesktopLabelBanks.Merge(new[] { a, b });
        check(merged.Length == 1 && merged[0].Bounds == new Rectangle(0, 160, 226, 40)
            && merged[0].Members!.Length == 2,
            "touching long desktop names form one continuous snow ledge across their small gap");
        var reversed = DesktopLabelBanks.Merge(new[] { b, a });
        check(reversed.Single().Id == merged.Single().Id,
            "merged label identity is independent of enumeration order");
        var chain = DesktopLabelBanks.Merge(new[] { a, b, Label(-9103, 230, 160) });
        check(chain.Length == 1 && chain[0].Members!.Length == 3,
            "a row of several connected names merges transitively");
        check(DesktopLabelBanks.Merge(new[] { a, b with { Bounds = new Rectangle(130, 160, 112, 40) } }).Length == 2
            && DesktopLabelBanks.Merge(new[] { a, Label(-9103, 0, 280) }).Length == 2
            && DesktopLabelBanks.Merge(new[] { a, b with { Owner = new IntPtr(9002) } }).Length == 2,
            "real gaps, different rows and different desktop owners remain separate");
        var jitter = DesktopLabelBanks.Merge(new[] { a, Label(-9102, 120, 160) }, merged);
        check(jitter.Length == 1 && jitter[0].Id == merged[0].Id
            && DesktopLabelBanks.Merge(new[] { a, Label(-9102, 134, 160) }, jitter).Length == 2,
            "small label-gap jitter preserves a joined bank, while a real separation opens it");

        using var field = new SnowField(new SnowSettings { Wind = 0, SnowDepth = 30 }, IntPtr.Zero);
        field.SetBounds(900, 700, 0, 0);
        void Apply(ShellEdge[] edges)
        {
            var list = new List<Surface>();
            field.ApplyDesktopBanks(edges, list, new HashSet<IntPtr>(), validateOwners: false);
            field._surfaces = list.ToArray();
            field.BuildSnowRidges();
            field.SyncSurfaces(1.0 / 60);
        }
        Apply(DesktopLabelBanks.Merge(new[] { a }));
        var first = field._surfaces[0];
        Apply(DesktopLabelBanks.Merge(new[] { a, b with { Bounds = new Rectangle(130, 160, 112, 40) } }));
        var second = field._surfaces.Single(s => s.Handle != first.Handle);
        // Preserve the seam fixture's original volume with smaller snow grains.
        field._flakes = Enumerable.Range(0, 120).Select(index =>
        {
            int i = index / 4;
            return new Flake
            {
                State = FlakeState.Settling, LandedOn = i < 15 ? first : second,
                OffsetX = i < 15 ? 90 + i : i - 15 + 2,
                X = i < 15 ? 90 + i : 132 + i - 15, Y = 158, Size = 2,
                BaseAlpha = 1, SettleLife = 60, SettleTime = 10, LooseSnow = true,
            };
        }).ToArray();
        var worldX = field._flakes.Select(f => f.X).ToArray();
        Apply(merged);
        check(field._flakes.All(f => f.State == FlakeState.Settling && f.LandedOn == field._surfaces.Single())
            && field._flakes.Select(f => f.X).SequenceEqual(worldX)
            && field._flakes.All(f => f.SettleTime == 10 && f.SettleLife == 60),
            "merging existing banks preserves every snow grain, world position and melt age");
        var bank = field._surfaces.Single();
        check(field.FindSurface(113, 113, 120, 170) == bank
            && bank.SnowHeights[37] > 4 && bank.SnowHeights[38] > 4,
            "the old inter-label seam has continuous rendered snow and a single receiving collider");
        bool stable = true;
        for (int frame = 0; frame < 120; frame++)
        {
            Apply(DesktopLabelBanks.Merge(new[] { a, Label(-9102, frame % 2 == 0 ? 120 : 114, 160) }, merged));
            foreach (ref var f in field._flakes.AsSpan()) field.UpdateSettling(ref f, 1.0 / 60);
            stable &= field._flakes.All(f => f.State == FlakeState.Settling)
                && field._flakes.Select(f => f.X).SequenceEqual(worldX);
        }
        check(stable && field._flakes.All(f => Math.Abs(f.SettleTime - 12) < 0.00001),
            "repeated label-boundary jitter does not detach or flash snow at the former seam");
        Apply(DesktopLabelBanks.Merge(new[] { a, Label(-9102, 130, 160) }));
        check(field._flakes.All(f => f.State == FlakeState.Settling && f.LandedOn is { Alive: true })
            && field._flakes.Select(f => f.X).SequenceEqual(worldX),
            "splitting a joined label bank reassigns supported grains without teleporting them");

        using var providerEntered = new ManualResetEventSlim();
        using var providerRelease = new ManualResetEventSlim();
        using var slowShell = new ShellSurfaceScanner(collectOverride: _ =>
        {
            providerEntered.Set();
            providerRelease.Wait(TimeSpan.FromSeconds(4));
            return Array.Empty<ShellEdge>();
        });
        int reads = 0;
        using var labels = new ShellSurfaceScanner(desktopOnly: true, collectOverride: _ =>
            Interlocked.Increment(ref reads) <= 2 ? new[] { a, b } : null);
        var request = new ShellScanRequest(7, true, true, true, Array.Empty<ShellRoot>());
        try
        {
            slowShell.Request(request);
            check(providerEntered.Wait(1000), "a blocked external shell provider is reproduced on its own worker");
            labels.Request(request);
            check(SpinWait.SpinUntil(() => labels.Snapshot != null, 1000)
                && DesktopSnapshotUsable(labels.Snapshot, 7) && slowShell.Snapshot == null,
                "desktop-label scanning and snow remain available while shell accessibility is blocked");
            var before = labels.Snapshot;
            labels.Request(request);
            check(SpinWait.SpinUntil(() => !ReferenceEquals(before, labels.Snapshot), 1000),
                "desktop labels continue refreshing without waiting for a blocked shell provider");
            var complete = labels.Snapshot;
            labels.Request(request);
            check(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 3, 1000)
                && ReferenceEquals(complete, labels.Snapshot),
                "a failed label read keeps the last complete snapshot instead of publishing a partial bank");
            var stale = complete! with { Timestamp = Stopwatch.GetTimestamp() - Stopwatch.Frequency * 3 };
            check(!DesktopSnapshotUsable(stale, 7) && !DesktopSnapshotUsable(complete, 8),
                "expired or previous-display label geometry cannot leave permanent ghost supports");
        }
        finally { providerRelease.Set(); }
    }

    private static void RunWindUiChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings { Wind = 2, WindDirection = 90 }, IntPtr.Zero);
        field.SetBounds(900, 700, 0, 0);
        field._surfaces = Array.Empty<Surface>();
        var source = field.Settings.Clone();
        source.Fps = 24;
        source.Style = SnowStyle.Crystal;
        source.Opacity = .8;
        int calls = 0;
        SnowSettings? submitted = null;
        using var panel = new SettingsWindow(source, value => submitted = value, (strength, direction) =>
        {
            calls++;
            source.Wind = strength; source.WindDirection = direction;
            field.Settings = source.Clone();
        });
        IEnumerable<Control> Descendants(Control control)
        {
            foreach (Control child in control.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }
        var controls = Descendants(panel).OfType<NumericUpDown>().ToArray();
        var directionInput = controls.Single(c => c.AccessibleName!.StartsWith("风吹向"));
        var strengthInput = controls.Single(c => c.AccessibleName!.StartsWith("风力"));
        var height = controls.Single(c => c.AccessibleName!.StartsWith("雪堆最大"));
        height.Value = 55; // An unrelated unsaved edit.
        var styleSelector = Descendants(panel).OfType<ComboBox>().Single(c => c.AccessibleName == "落雪形态");
        var shapeMix = controls.Single(c => c.AccessibleName!.StartsWith("手绘形态占比"));
        check(styleSelector.Top < shapeMix.Top && styleSelector.Right == shapeMix.Right
            && styleSelector.Width == shapeMix.Width,
            "the snow-style selector uses the same right-aligned setting row as numeric controls");
        var fresh = new Flake { State = FlakeState.Falling, X = 450, Y = 100, Size = 3 };
        var loose = fresh; loose.LooseSnow = true; loose.SettleLife = 60;
        directionInput.Text = "0";
        panel.ApplyWindPreview();
        for (int i = 0; i < 120; i++)
        {
            field.UpdateFalling(ref fresh, 1.0 / 120, 900, 700);
            field.UpdateFalling(ref loose, 1.0 / 120, 900, 700);
        }
        check(calls == 1 && fresh.Vx > 90 && loose.Vx > 70 && source.SnowDepth == 14,
            "editing wind direction in the real settings control bends existing fresh and loose snow without Apply");
        directionInput.Value = 180;
        panel.ApplyWindPreview();
        double oldVx = fresh.Vx;
        field.UpdateFalling(ref fresh, 1.0 / 120, 900, 700);
        check(fresh.Vx > 0 && fresh.Vx < oldVx,
            "a UI wind reversal immediately changes acceleration while preserving airborne momentum");
        for (int i = 0; i < 120; i++)
        {
            field.UpdateFalling(ref fresh, 1.0 / 120, 900, 700);
            field.UpdateFalling(ref loose, 1.0 / 120, 900, 700);
        }
        check(fresh.Vx < -90 && loose.Vx < -50,
            "both fresh and detached snow actually reverse horizontal travel after changing the UI direction");
        strengthInput.Value = 0;
        panel.ApplyWindPreview();
        check(source.Wind == 0 && source.WindDirection == 180,
            "wind strength changes share the same live settings path and can disable wind");
        directionInput.Text = "999";
        panel.ApplyWindPreview();
        check(source.WindDirection >= 0 && source.WindDirection <= 360,
            "the real numeric control normalizes out-of-range input before submitting wind");
        var checks = Descendants(panel).OfType<CheckBox>().ToArray();
        checks.Single(c => c.AccessibleName == "点击爆散").Checked = true;
        checks.Single(c => c.AccessibleName!.StartsWith("鼠标划过")).Checked = true;
        directionInput.Value = 270;
        panel.ApplyValues();
        check(controls.Length == 17 && checks.Length == 14 && submitted != null
            && submitted.ClickBurst && submitted.MouseInteraction
            && submitted.SnowDepth == 55 && submitted.WindDirection == 270,
            "winter settings submit numeric fields and toggles including mouse wind and click burst");
        check(submitted != null && submitted.Fps == 24 && submitted.Style == SnowStyle.Crystal
            && submitted.Opacity == .8 && source.SnowDepth == 14 && !source.ClickBurst,
            "winter settings initialize the saved style and preserve preferences without mutating pending source values");
        styleSelector.SelectedIndex = (int)SnowStyle.HandDrawn;
        panel.ApplyValues();
        check(submitted?.Style == SnowStyle.HandDrawn && source.Style == SnowStyle.Crystal,
            "the settings style selector submits hand-drawn snowflakes only on Apply");
        height.Value = 77;
        submitted = null;
        int previousCalls = calls;
        panel.ShowGuide(true);
        check(panel.GuideSelected && panel.AcceptButton == null && submitted == null && calls == previousCalls,
            "opening the introduction does not apply settings or expose an Enter-key save action");
        var tiles = Descendants(panel).OfType<IceFormTile>().ToArray();
        check(tiles.Length == SnowflakeArtwork.Count && tiles.Select(t => t.AccessibleName).Distinct().Count() == 16
            && tiles.All(t => !string.IsNullOrWhiteSpace(t.AccessibleDescription)),
            "the introduction includes all sixteen illustrated forms with distinct names and descriptions");
        WinterScrollPanel.RunGuideChecks(panel, check);
        panel.ShowGuide(false);
        check(!panel.GuideSelected && panel.AcceptButton != null && height.Value == 77
            && styleSelector.SelectedIndex == (int)SnowStyle.HandDrawn && submitted == null && calls == previousCalls,
            "returning from the guide preserves pending height and style without saving them");
        WinterScrollPanel.RunChecks(panel, check);
    }
}
