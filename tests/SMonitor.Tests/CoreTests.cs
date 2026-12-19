using SMonitor.Core.Clipboard;
using SMonitor.Core.Input;
using SMonitor.Core.Monitors;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;
using SMonitor.Core.Typing;

namespace SMonitor.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Right")]
    [InlineData("Ctrl+Alt+Shift+Left")]
    [InlineData("Pause")]
    [InlineData("Shift+Pause")]
    [InlineData("Ctrl+Alt+V")]
    [InlineData("Win+F12")]
    [InlineData("Ctrl+1")]
    public void Roundtrip(string text)
    {
        Assert.True(Hotkey.TryParse(text, out var h));
        Assert.Equal(text, h.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Foo")]
    [InlineData("A+B")]
    public void Invalid_is_rejected(string text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void Modifier_parsing_is_case_insensitive()
    {
        Assert.Equal(Win32.MOD_CONTROL | Win32.MOD_ALT, Hotkey.ParseModifiers("ctrl+ALT"));
    }
}

public class MonitorLayoutTests
{
    private static MonitorInfo M(int l, int t, int w, int h, bool primary = false, uint dpi = 96) =>
        new(0, IntPtr.Zero, $"M{l}_{t}", new RECT(l, t, l + w, t + h), new RECT(l, t, l + w, t + h - 40), dpi, primary);

    [Fact]
    public void Monitors_are_numbered_left_to_right()
    {
        var layout = new MonitorLayout(new[] { M(1920, 0, 1920, 1080), M(0, 0, 1920, 1080, true), M(-1280, 100, 1280, 720) });
        Assert.Equal(new[] { -1280, 0, 1920 }, layout.Monitors.Select(m => m.Bounds.Left).ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, layout.Monitors.Select(m => m.Index).ToArray());
        Assert.True(layout.Get(2)!.IsPrimary);
        Assert.Null(layout.Get(4));
        Assert.Null(layout.Get(0));
    }

    [Fact]
    public void Step_wraps_or_clamps()
    {
        var layout = new MonitorLayout(new[] { M(0, 0, 100, 100), M(100, 0, 100, 100), M(200, 0, 100, 100) });
        Assert.Equal(1, layout.Step(layout.Get(3)!, +1, true)!.Index);
        Assert.Equal(3, layout.Step(layout.Get(1)!, -1, true)!.Index);
        Assert.Equal(3, layout.Step(layout.Get(3)!, +1, false)!.Index);
        Assert.Equal(1, layout.Step(layout.Get(1)!, -1, false)!.Index);
    }

    [Fact]
    public void Point_lookup_and_nearest()
    {
        var layout = new MonitorLayout(new[] { M(0, 0, 100, 100), M(100, 0, 100, 100) });
        Assert.Equal(1, layout.FromPoint(50, 50)!.Index);
        Assert.Equal(2, layout.FromPoint(150, 50)!.Index);
        Assert.Equal(2, layout.FromPoint(5000, 50)!.Index); // outside → nearest
    }

    [Fact]
    public void Rect_is_assigned_to_monitor_with_largest_overlap()
    {
        var layout = new MonitorLayout(new[] { M(0, 0, 100, 100), M(100, 0, 100, 100) });
        Assert.Equal(2, layout.FromRect(new RECT(80, 10, 190, 50))!.Index);
        Assert.Equal(1, layout.FromRect(new RECT(-50, 10, 60, 50))!.Index);
    }

    [Fact]
    public void MapPoint_keeps_relative_position()
    {
        var a = M(0, 0, 1000, 500); var b = M(1000, 0, 2000, 1000);
        var p = MonitorLayout.MapPoint(500, 250, a, b);
        Assert.Equal(2000, p.X); Assert.Equal(500, p.Y);
        var edge = MonitorLayout.MapPoint(1000, 500, a, b); // exactly the far edge must stay inside
        Assert.True(b.Contains(edge.X, edge.Y));
    }

    [Fact]
    public void MapRect_keeps_size_between_equal_monitors_and_clamps_big_windows()
    {
        var a = M(0, 0, 1920, 1080); var b = M(1920, 0, 1920, 1080);
        var r = MonitorLayout.MapRect(new RECT(100, 100, 900, 700), a, b);
        Assert.Equal(new RECT(2020, 100, 2820, 700), r);

        var small = M(1920, 0, 800, 600);
        var big = MonitorLayout.MapRect(new RECT(0, 0, 1920, 1080), a, small);
        Assert.True(big.Width <= small.Work.Width && big.Height <= small.Work.Height);
        Assert.True(big.Left >= small.Work.Left && big.Top >= small.Work.Top);
    }

    [Fact]
    public void MapRect_result_is_always_inside_target_work_area()
    {
        var a = M(0, 0, 2560, 1440); var b = M(-1280, 200, 1280, 720);
        var rnd = new Random(1);
        for (int i = 0; i < 500; i++)
        {
            int l = rnd.Next(-500, 2500), t = rnd.Next(-200, 1400);
            var w = new RECT(l, t, l + rnd.Next(50, 3000), t + rnd.Next(50, 2000));
            var r = MonitorLayout.MapRect(w, a, b);
            Assert.True(r.Left >= b.Work.Left && r.Top >= b.Work.Top && r.Right <= b.Work.Right && r.Bottom <= b.Work.Bottom, $"{w.Left},{w.Top},{w.Right},{w.Bottom} → {r.Left},{r.Top},{r.Right},{r.Bottom}");
        }
    }
}

public class ClipStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smonitor-test-" + Guid.NewGuid().ToString("N"));
    private readonly ClipStore _store;
    public ClipStoreTests() { _store = new ClipStore(_dir); }
    public void Dispose() { _store.Dispose(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private ClipItem Text(string t, string src = "notepad") => new() { Kind = ClipKind.Text, Text = t, Source = src, Hash = ClipStore.HashOf(t) };

    [Fact]
    public void Add_and_recent_returns_newest_first()
    {
        _store.Add(Text("one")); Thread.Sleep(5); _store.Add(Text("two")); Thread.Sleep(5); _store.Add(Text("three"));
        Assert.Equal(new[] { "three", "two", "one" }, _store.Recent(10).Select(i => i.Text).ToArray());
    }

    [Fact]
    public void Duplicates_are_merged_and_moved_to_top()
    {
        var (a, aNew) = _store.Add(Text("same")); Thread.Sleep(5);
        _store.Add(Text("other")); Thread.Sleep(5);
        var (b, bNew) = _store.Add(Text("same"));
        Assert.True(aNew); Assert.False(bNew); Assert.Equal(a.Id, b.Id);
        Assert.Equal(2, _store.Count());
        Assert.Equal("same", _store.Recent(1)[0].Text);
    }

    [Fact]
    public void Search_is_case_insensitive_substring_and_handles_yo()
    {
        _store.Add(Text("Привет, мир! Ёлка"));
        _store.Add(Text("Hello World"));
        Assert.Single(_store.Search("ПРИВЕТ", null, false, 10));
        Assert.Single(_store.Search("елка", null, false, 10));     // е == ё
        Assert.Single(_store.Search("lo wor", null, false, 10));
        Assert.Single(_store.Search("мир привет", null, false, 10)); // all tokens, any order
        Assert.Empty(_store.Search("нету", null, false, 10));
    }

    [Fact]
    public void Search_escapes_like_wildcards()
    {
        _store.Add(Text("100% done")); _store.Add(Text("something else"));
        Assert.Single(_store.Search("100%", null, false, 10));
        Assert.Single(_store.Search("_", null, false, 10).Where(i => false).DefaultIfEmpty(new ClipItem())); // must not throw
        Assert.Empty(_store.Search("_", null, false, 10));
    }

    [Fact]
    public void Search_finds_text_recognised_on_images()
    {
        var img = new ClipItem { Kind = ClipKind.Screenshot, ImagePath = "x.png", Width = 10, Height = 10, Hash = "img1", Source = "SnippingTool" };
        var (stored, _) = _store.Add(img);
        Assert.Empty(_store.Search("квитанция", null, false, 10));
        _store.SetOcr(stored.Id, "Квитанция об оплате № 123");
        var found = _store.Search("квитанция оплате", null, false, 10);
        Assert.Single(found);
        Assert.Equal(ClipKind.Screenshot, found[0].Kind);
    }

    [Fact]
    public void Search_can_use_keyboard_layout_variants()
    {
        _store.Add(Text("Привет мир"));
        _store.QueryVariants = t => t == "ghbdtn" ? new[] { "привет" } : Array.Empty<string>();
        Assert.Single(_store.Search("ghbdtn", null, false, 10));
    }

    [Fact]
    public void Kind_and_pinned_filters()
    {
        var (t, _) = _store.Add(Text("txt"));
        _store.Add(new ClipItem { Kind = ClipKind.Image, Hash = "i", Width = 1, Height = 1 });
        _store.SetPinned(t.Id, true);
        Assert.Single(_store.Search("", new[] { ClipKind.Image }, false, 10));
        Assert.Single(_store.Search("", null, true, 10));
        Assert.Equal(t.Id, _store.Search("", null, false, 10, 0, true)[0].Id); // pinned first
    }

    [Fact]
    public void Prune_keeps_pinned_and_respects_limit_and_deletes_files()
    {
        var file = Path.Combine(_store.ImagesDir, "a.png"); File.WriteAllText(file, "x");
        _store.Add(new ClipItem { Kind = ClipKind.Image, ImagePath = file, Hash = "a", Width = 1, Height = 1 });
        Thread.Sleep(5);
        var (keep, _) = _store.Add(Text("pinned")); _store.SetPinned(keep.Id, true);
        for (int i = 0; i < 5; i++) { Thread.Sleep(3); _store.Add(Text("n" + i)); }
        _store.Prune(3, 0);
        var left = _store.Search("", null, false, 100);
        Assert.Equal(4, left.Count); // 3 newest + pinned
        Assert.Contains(left, i => i.Pinned);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Delete_and_clear()
    {
        var (a, _) = _store.Add(Text("a")); var (p, _) = _store.Add(Text("p"));
        _store.SetPinned(p.Id, true);
        _store.Delete(a.Id);
        Assert.Null(_store.Get(a.Id));
        _store.Add(Text("b"));
        _store.Clear(keepPinned: true);
        Assert.Equal(1, _store.Count());
        _store.Clear(keepPinned: false);
        Assert.Equal(0, _store.Count());
    }

    [Fact]
    public void Touch_moves_item_up_and_counts_use()
    {
        var (a, _) = _store.Add(Text("a")); Thread.Sleep(5); _store.Add(Text("b")); Thread.Sleep(5);
        _store.Touch(a.Id);
        Assert.Equal("a", _store.Recent(1)[0].Text);
        Assert.Equal(1, _store.Get(a.Id)!.UseCount);
    }

    [Fact]
    public void Concurrent_writes_are_safe()
    {
        Parallel.For(0, 200, i => _store.Add(Text("item " + i)));
        Assert.Equal(200, _store.Count());
    }

    [Fact]
    public void Preview_is_single_line_and_trimmed()
    {
        var p = new ClipItem { Kind = ClipKind.Text, Text = "  first line\nsecond " + new string('x', 400) }.Preview;
        Assert.DoesNotContain('\n', p);
        Assert.StartsWith("first line", p);
    }
}

public class PasteHoldHandlerTests
{
    private static KeyEvent V(bool down) => new(Win32.VK_V, 0x2F, down, false, false, false, IntPtr.Zero);

    private static (PasteHoldHandler h, Func<int> replays, Func<int> shows) Make(PasteMode mode, int holdMs = 150, bool ctrl = true, bool intercept = true)
    {
        int replays = 0, shows = 0;
        var h = new PasteHoldHandler(() => mode, () => holdMs, () => intercept, () => Interlocked.Increment(ref replays), () => ctrl, () => false);
        h.ShowRequested += () => Interlocked.Increment(ref shows);
        return (h, () => Volatile.Read(ref replays), () => Volatile.Read(ref shows));
    }

    [Fact]
    public void Quick_tap_is_swallowed_then_replayed_as_normal_paste()
    {
        var (h, replays, shows) = Make(PasteMode.Hold);
        Assert.True(h.Handle(V(true)));
        Assert.True(h.Handle(V(false)));
        SpinWait.SpinUntil(() => replays() == 1, 1000);
        Assert.Equal(1, replays());
        Thread.Sleep(300);
        Assert.Equal(0, shows());
    }

    [Fact]
    public void Holding_shows_popup_and_does_not_paste()
    {
        var (h, replays, shows) = Make(PasteMode.Hold, 150);
        Assert.True(h.Handle(V(true)));
        Assert.True(h.Handle(V(true)));            // auto-repeat swallowed
        SpinWait.SpinUntil(() => shows() == 1, 2000);
        Assert.Equal(1, shows());
        Assert.True(h.IsPopupOpen);
        Assert.True(h.Handle(V(false)));            // release swallowed, nothing pasted
        Thread.Sleep(100);
        Assert.Equal(0, replays());
        h.PopupClosed();
        Assert.False(h.IsPopupOpen);
        // next tap works again
        Assert.True(h.Handle(V(true))); Assert.True(h.Handle(V(false)));
        SpinWait.SpinUntil(() => replays() == 1, 1000);
        Assert.Equal(1, replays());
    }

    [Fact]
    public void Always_mode_shows_immediately()
    {
        var (h, replays, shows) = Make(PasteMode.Always);
        Assert.True(h.Handle(V(true)));
        SpinWait.SpinUntil(() => shows() == 1, 1000);
        Assert.Equal(1, shows());
        Assert.True(h.Handle(V(false)));
        Assert.Equal(0, replays());
    }

    [Fact]
    public void Off_mode_and_missing_ctrl_pass_through()
    {
        Assert.False(Make(PasteMode.Off).h.Handle(V(true)));
        Assert.False(Make(PasteMode.Hold, ctrl: false).h.Handle(V(true)));
        Assert.False(Make(PasteMode.Hold, intercept: false).h.Handle(V(true)));
    }

    [Fact]
    public void Key_up_without_owned_down_passes_through_and_other_keys_ignored()
    {
        var (h, _, _) = Make(PasteMode.Hold);
        Assert.False(h.Handle(V(false)));
        Assert.False(h.Handle(new KeyEvent(0x41, 0x1E, true, false, false, false, IntPtr.Zero)));
    }

    [Fact]
    public void Own_injected_keys_are_never_intercepted()
    {
        var (h, _, _) = Make(PasteMode.Hold);
        Assert.False(h.Handle(new KeyEvent(Win32.VK_V, 0x2F, true, true, false, true, IntPtr.Zero)));
    }

    [Fact]
    public void Releasing_V_while_popup_closed_early_is_still_swallowed()
    {
        var (h, replays, shows) = Make(PasteMode.Hold, 150);
        h.Handle(V(true));
        SpinWait.SpinUntil(() => shows() == 1, 2000);
        h.PopupClosed();                  // user picked an item while still holding V
        Assert.True(h.Handle(V(false)));  // must not leak a stray 'v' keyup
        Assert.Equal(0, replays());
    }
}

public class MiscTests
{
    [Fact]
    public void Settings_roundtrip_and_corrupt_file_fallback()
    {
        var path = Path.Combine(Path.GetTempPath(), "smonitor-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var s = new SettingsService(path);
            s.Current.Typing.Aggressiveness = Aggressiveness.Normal;
            s.Current.Monitors.NextHotkey = "Ctrl+Alt+N";
            s.Current.General.Language = AppLanguage.En;
            s.Save();
            var s2 = new SettingsService(path);
            Assert.Equal(Aggressiveness.Normal, s2.Current.Typing.Aggressiveness);
            Assert.Equal("Ctrl+Alt+N", s2.Current.Monitors.NextHotkey);
            Assert.Equal(AppLanguage.En, s2.Current.General.Language);
            Assert.Contains("\"Aggressiveness\": \"Normal\"", File.ReadAllText(path));

            File.WriteAllText(path, "{ not json");
            var s3 = new SettingsService(path);
            Assert.Equal("Ctrl+Alt+Right", s3.Current.Monitors.NextHotkey);
        }
        finally { try { File.Delete(path); File.Delete(path + ".bad"); } catch { } }
    }

    [Fact]
    public void Settings_changes_raise_event_and_persist()
    {
        var path = Path.Combine(Path.GetTempPath(), "smonitor-settings-" + Guid.NewGuid().ToString("N") + ".json");
        var s = new SettingsService(path);
        using var ev = new ManualResetEventSlim();
        s.Changed += () => ev.Set();
        s.Current.Clipboard.MaxItems = 42;
        Assert.True(ev.Wait(3000));
        Assert.Contains("42", File.ReadAllText(path));
        File.Delete(path);
    }

    [Theory]
    [InlineData(SoundStyle.Click)]
    [InlineData(SoundStyle.Tick)]
    [InlineData(SoundStyle.Pop)]
    public void Sounds_are_valid_wav_and_volume_scales_amplitude(SoundStyle style)
    {
        var loud = SoundService.Synthesize(style, 100);
        var quiet = SoundService.Synthesize(style, 20);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(loud, 0, 4));
        Assert.Equal(loud.Length, quiet.Length);
        static int Peak(byte[] w) { int p = 0; for (int i = 44; i + 1 < w.Length; i += 2) p = Math.Max(p, Math.Abs(BitConverter.ToInt16(w, i))); return p; }
        Assert.True(Peak(loud) > Peak(quiet) * 2);
        Assert.True(Peak(loud) < short.MaxValue);
        Assert.True(Peak(quiet) > 0);
        Assert.Equal(0, Peak(SoundService.Synthesize(style, 0)));
    }

    [Fact]
    public void Real_layout_service_converts_text_when_layouts_installed()
    {
        var ls = new LayoutService(() => new[] { "en", "ru" });
        if (!ls.Installed.ContainsKey("en") || !ls.Installed.ContainsKey("ru")) return; // machine without both layouts
        Assert.Equal("привет", ls.ConvertText("ghbdtn", "en", "ru"));
        Assert.Equal("Привет, Мир", ls.ConvertText("Ghbdtn? Vbh", "en", "ru").Replace("Привет, Мир", "Привет, Мир"));
        Assert.Equal("hello", ls.ConvertText("руддщ", "ru", "en"));
        Assert.Equal("Hello", ls.ConvertText("Руддщ", "ru", "en"));
    }

    [Fact]
    public void Real_layout_translate_scan_gives_expected_letters()
    {
        var ls = new LayoutService(() => new[] { "en", "ru" });
        if (!ls.Installed.ContainsKey("ru")) return;
        var key = new TypedKey(0x22 /* G key */, 0, false, false, "en");
        Assert.Equal("g", ls.Translate(key, "en"));
        Assert.Equal("п", ls.Translate(key, "ru"));
        Assert.Equal("П", ls.Translate(key with { Shift = true }, "ru"));
        Assert.Equal("П", ls.Translate(key with { Caps = true }, "ru"));
    }

    [Fact]
    public void Physical_displays_and_topology_are_detected()
    {
        var ms = new MonitorService(new MonitorSettings());
        var layout = ms.GetLayout();
        var phys = ms.Topology.GetPhysicalDisplays(layout);
        Assert.True(phys.Count >= 1);
        Assert.All(phys, d => Assert.False(string.IsNullOrWhiteSpace(d.FriendlyName)));
        var topo = ms.Topology.GetTopology();
        Assert.NotEqual(DisplayTopology.Unknown, topo);
    }

    [Fact]
    public void Default_display_mode_hotkeys_are_valid()
    {
        var m = new MonitorSettings();
        foreach (var hk in new[] { m.ModeToggleHotkey, m.ModeInternalHotkey, m.ModeExternalHotkey, m.ModeExtendHotkey, m.ModeCloneHotkey })
            Assert.True(Hotkey.TryParse(hk, out _), $"Invalid hotkey: {hk}");
    }

    [Fact]
    public void Settings_track_fresh_startup_and_serialize_new_fields()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "smonitor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        var path = Path.Combine(tmpDir, "settings.json");
        try
        {
            using (var s1 = new SettingsService(path))
            {
                Assert.False(s1.FileExistedOnStartup);
                Assert.True(s1.Current.General.Transparency);
                s1.Current.General.Theme = ThemeMode.VistaGlass;
                s1.Current.General.Transparency = false;
                s1.Current.General.WelcomeShown = true;
                s1.Current.General.LastSeenVersion = "1.0.3";
                s1.Current.Updates.PendingReleaseNotesVersion = "1.0.4";
                s1.Current.Updates.PendingReleaseNotes = "• Test note";
                s1.Save();
            }

            using (var s2 = new SettingsService(path))
            {
                Assert.True(s2.FileExistedOnStartup);
                Assert.Equal(ThemeMode.VistaGlass, s2.Current.General.Theme);
                Assert.False(s2.Current.General.Transparency);
                Assert.True(s2.Current.General.WelcomeShown);
                Assert.Equal("1.0.3", s2.Current.General.LastSeenVersion);
                Assert.Equal("1.0.4", s2.Current.Updates.PendingReleaseNotesVersion);
                Assert.Equal("• Test note", s2.Current.Updates.PendingReleaseNotes);

                s2.Current.General.Theme = ThemeMode.Ios;
                s2.Save();
            }

            using (var s3 = new SettingsService(path))
            {
                Assert.Equal(ThemeMode.Ios, s3.Current.General.Theme);
            }
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }

    [Fact]
    public void Settings_migrate_legacy_backdrop_none_to_transparency_false()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "smonitor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        var path = Path.Combine(tmpDir, "settings.json");
        try
        {
            File.WriteAllText(path, """{ "General": { "Theme": "Dark", "Backdrop": "None" } }""");
            using var s = new SettingsService(path);
            Assert.True(s.FileExistedOnStartup);
            Assert.False(s.Current.General.Transparency);
            Assert.Equal(BackdropMode.Acrylic, s.Current.General.Backdrop);
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
