using System.IO;
using System.Runtime.InteropServices;
using KisayolBot.Models;
using KisayolBot.Services;

namespace KisayolBot.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    public static async Task<int> Main()
    {
        Run("Win32Native INPUT struct boyutu doğrulaması", TestWin32InputStructSize);
        Run("TriggerBinding gösterim ve doğrulama kuralları", TestTriggerBinding);
        Run("TriggerMatcher klavye/mouse eşleşme, tekrar engelleme ve debounce", TestTriggerMatcher);
        Run("ConfigStore kaydetme, yükleme ve bozuk JSON kurtarma", TestConfigStore);
        await RunAsync("MacroExecutor Enter açıkken tam sıra ve pano geri yükleme", TestMacroExecutorWithEnter);
        await RunAsync("MacroExecutor Enter kapalıyken sadece yapıştırma", TestMacroExecutorWithoutEnter);
        await RunAsync("MacroExecutor pano koruma kapalı ve harici değişim koruması", TestMacroExecutorClipboardGuards);
        Run("RegistryStartupManager komut formatı", TestStartupCommandFormatting);
        Run("TurkishQKeyboard komşuluk ve Türkçe büyük/küçük harf kuralları", TestTurkishQKeyboard);
        Run("RandomSentenceSelector 10 yazı bekleme ve 11. yazıda rastgelelik", TestRandomSentenceSelector);
        Run("HumanTypingPlanner hatasız ve Türkçe Q hatalı/düzeltmeli yazım", TestHumanTypingPlanner);
        await RunAsync("MacroExecutor rastgele mod Enter açık ve kapalı entegrasyonu", TestMacroExecutorRandomMode);
        Run("ConfigStore rastgele mod alanları gidiş-dönüş", TestConfigStoreRandomFields);

        Console.WriteLine();
        Console.WriteLine($"Toplam: {_passed + _failed}, Başarılı: {_passed}, Başarısız: {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{message} (Beklenen: '{expected}', Gerçek: '{actual}')");
        }
    }

    private static void TestWin32InputStructSize()
    {
        var expected = IntPtr.Size == 8 ? 40 : 28;
        var actual = Marshal.SizeOf<Win32Native.INPUT>();
        AssertEqual(expected, actual, "Win32 INPUT struct boyutu platformla uyumlu değil");
    }

    private static void TestTriggerBinding()
    {
        var f8 = TriggerBinding.FromKeyboard(0x77);
        Assert(f8.IsValid(), "F8 geçerli olmalı");
        Assert(!f8.IsBareTypingKey(), "F8 yazma tuşu sayılmamalı");
        AssertEqual("F8", f8.ToDisplayString(), "F8 gösterimi");

        var ctrlShiftV = TriggerBinding.FromKeyboard('V', TriggerModifiers.Ctrl | TriggerModifiers.Shift);
        Assert(ctrlShiftV.IsValid(), "Ctrl+Shift+V geçerli olmalı");
        Assert(!ctrlShiftV.IsBareTypingKey(), "Modifier varken bare typing key olmamalı");
        AssertEqual("Ctrl + Shift + V", ctrlShiftV.ToDisplayString(), "Ctrl+Shift+V gösterimi");

        var bareA = TriggerBinding.FromKeyboard('A');
        Assert(bareA.IsValid(), "Tek başına A geçerli ama uyarılı olmalı");
        Assert(bareA.IsBareTypingKey(), "Tek başına A bare typing key olmalı");

        var bareEsc = TriggerBinding.FromKeyboard(0x1B);
        Assert(!bareEsc.IsValid(), "ESC atanamamalı");

        var bareModifier = TriggerBinding.FromKeyboard(0xA2); // VK_LCONTROL
        Assert(!bareModifier.IsValid(), "Tek başına modifier atanamamalı");

        var middle = TriggerBinding.FromMouse(MouseTriggerButton.Middle);
        Assert(middle.IsValid(), "Orta tık geçerli olmalı");
        AssertEqual("Orta Tık", middle.ToDisplayString(), "Orta Tık gösterimi");

        var x1 = TriggerBinding.FromMouse(MouseTriggerButton.XButton1);
        Assert(x1.IsValid(), "Mouse 4 geçerli olmalı");
        AssertEqual("Mouse 4 (Geri)", x1.ToDisplayString(), "Mouse 4 gösterimi");

        var x2 = TriggerBinding.FromMouse(MouseTriggerButton.XButton2);
        Assert(x2.IsValid(), "Mouse 5 geçerli olmalı");
        AssertEqual("Mouse 5 (İleri)", x2.ToDisplayString(), "Mouse 5 gösterimi");

        var bareRight = TriggerBinding.FromMouse(MouseTriggerButton.Right);
        Assert(bareRight.IsBareLeftOrRightClick(), "Yalın sağ tık işaretlenmeli");
        Assert(!bareRight.IsValid(), "Yalın sağ tık geçersiz olmalı");

        var ctrlRight = TriggerBinding.FromMouse(MouseTriggerButton.Right, TriggerModifiers.Ctrl);
        Assert(ctrlRight.IsValid(), "Ctrl + Sağ Tık geçerli olmalı");
        AssertEqual("Ctrl + Sağ Tık", ctrlRight.ToDisplayString(), "Ctrl+Sağ Tık gösterimi");

        AssertEqual(ctrlRight, ctrlRight.Clone(), "Clone eşit olmalı");
    }

    private static void TestTriggerMatcher()
    {
        var matcher = new TriggerMatcher(debounceMs: 150);
        var s1 = new ShortcutItem
        {
            Id = "k1",
            Trigger = TriggerBinding.FromKeyboard('1', TriggerModifiers.Ctrl),
            Text = "https://example.com/1",
            PressEnter = true,
            Enabled = true
        };
        var s2 = new ShortcutItem
        {
            Id = "m1",
            Trigger = TriggerBinding.FromMouse(MouseTriggerButton.XButton1),
            Text = "https://example.com/m",
            PressEnter = false,
            Enabled = true
        };
        var sDisabled = new ShortcutItem
        {
            Id = "d1",
            Trigger = TriggerBinding.FromKeyboard(0x78), // F9
            Text = "disabled",
            Enabled = false
        };
        matcher.UpdateShortcuts([s1, s2, sDisabled]);

        // Modifier farklıysa eşleşmez
        var bare1 = matcher.HandleKeyDown('1', TriggerModifiers.None, 1000);
        AssertEqual(MatchAction.PassThrough, bare1.Action, "Yalın 1 Ctrl+1 ile eşleşmemeli");

        // Ctrl+1 tetikler
        var hit = matcher.HandleKeyDown('1', TriggerModifiers.Ctrl, 1000);
        AssertEqual(MatchAction.TriggerAndSuppress, hit.Action, "Ctrl+1 tetiklenmeli");
        AssertEqual("k1", hit.Shortcut?.Id, "Eşleşen kısayol Id");

        // Basılı tutma (auto-repeat): KeyUp olmadan tekrar gelirse yalnızca bastırır
        var repeat = matcher.HandleKeyDown('1', TriggerModifiers.Ctrl, 1300);
        AssertEqual(MatchAction.SuppressOnly, repeat.Action, "Auto-repeat ikinci kez tetiklememeli");

        // KeyUp bastırılır
        AssertEqual(MatchAction.SuppressOnly, matcher.HandleKeyUp('1'), "Tetiklenen tuşun KeyUp olayı bastırılmalı");
        AssertEqual(MatchAction.PassThrough, matcher.HandleKeyUp('1'), "İkinci KeyUp geçmeli");

        // Debounce süresi dolmadan tekrar tetiklemez ama bastırır
        var debounced = matcher.HandleKeyDown('1', TriggerModifiers.Ctrl, 1100);
        AssertEqual(MatchAction.SuppressOnly, debounced.Action, "Debounce içinde tetiklememeli");
        AssertEqual(MatchAction.SuppressOnly, matcher.HandleKeyUp('1'), "Debounce KeyUp bastırılmalı");

        // Debounce sonrası tekrar tetikler
        var afterDebounce = matcher.HandleKeyDown('1', TriggerModifiers.Ctrl, 1200);
        AssertEqual(MatchAction.TriggerAndSuppress, afterDebounce.Action, "Debounce sonrası tetiklenmeli");
        matcher.HandleKeyUp('1');

        // Mouse XButton1
        var mouseHit = matcher.HandleMouseDown(MouseTriggerButton.XButton1, TriggerModifiers.None, 2000);
        AssertEqual(MatchAction.TriggerAndSuppress, mouseHit.Action, "Mouse 4 tetiklenmeli");
        AssertEqual("m1", mouseHit.Shortcut?.Id, "Mouse 4 Id");
        AssertEqual(MatchAction.SuppressOnly, matcher.HandleMouseUp(MouseTriggerButton.XButton1), "MouseUp bastırılmalı");

        // Pasif kısayol geçer
        AssertEqual(MatchAction.PassThrough, matcher.HandleKeyDown(0x78, TriggerModifiers.None, 2500).Action, "Pasif kısayol geçmeli");

        // Duraklatılmışken tüm tuşlar geçer
        matcher.IsPaused = true;
        AssertEqual(MatchAction.PassThrough, matcher.HandleKeyDown('1', TriggerModifiers.Ctrl, 3000).Action, "Paused iken geçmeli");
        AssertEqual(MatchAction.PassThrough, matcher.HandleMouseDown(MouseTriggerButton.XButton1, TriggerModifiers.None, 3000).Action, "Paused iken mouse geçmeli");
    }

    private static void TestConfigStore()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "KisayolBot_Test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var path = Path.Combine(tempDir, "config.json");
            var store = new ConfigStore(path);

            var cfg = new AppConfig
            {
                StartWithWindows = false,
                PreserveClipboard = true,
                Paused = true,
                Shortcuts =
                [
                    new ShortcutItem
                    {
                        Id = "s1",
                        Name = "Test",
                        Trigger = TriggerBinding.FromMouse(MouseTriggerButton.XButton2, TriggerModifiers.Alt),
                        Text = "https://örnek.test/yol?a=1&b=2",
                        PressEnter = false,
                        Enabled = true
                    }
                ]
            };

            store.Save(cfg);
            var loaded = store.Load();

            AssertEqual(false, loaded.StartWithWindows, "StartWithWindows");
            AssertEqual(true, loaded.PreserveClipboard, "PreserveClipboard");
            AssertEqual(true, loaded.Paused, "Paused");
            AssertEqual(1, loaded.Shortcuts.Count, "Shortcut sayısı");
            AssertEqual(false, loaded.Shortcuts[0].PressEnter, "PressEnter");
            AssertEqual("https://örnek.test/yol?a=1&b=2", loaded.Shortcuts[0].Text, "Türkçe metin");
            AssertEqual(MouseTriggerButton.XButton2, loaded.Shortcuts[0].Trigger.MouseButton, "MouseButton");
            AssertEqual(TriggerModifiers.Alt, loaded.Shortcuts[0].Trigger.Modifiers, "Modifiers");

            // Bozuk JSON kurtarma
            File.WriteAllText(path, "{ invalid json !!!");
            var recovered = store.Load();
            AssertEqual(0, recovered.Shortcuts.Count, "Bozuk JSON'da varsayılan config dönmeli");
            var backups = Directory.GetFiles(tempDir, "config.json.corrupt.*");
            Assert(backups.Length == 1, "Bozuk JSON yedeklenmeli");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task TestMacroExecutorWithEnter()
    {
        var clipboard = new FakeClipboardService("eski pano metni");
        var sender = new FakeInputSender();
        using var executor = new MacroExecutor(clipboard, sender, new BotLogger(Path.Combine(Path.GetTempPath(), "kb_unused.log")));
        executor.UpdateSettings(new AppConfig
        {
            PreserveClipboard = true,
            PasteDelayMs = 10,
            EnterDelayMs = 10,
            ClipboardRestoreDelayMs = 50
        });

        var item = new ShortcutItem
        {
            Trigger = TriggerBinding.FromKeyboard(0x77),
            Text = "https://site.com/test",
            PressEnter = true
        };

        await executor.ExecuteAsync(item);

        AssertEqual(
            "ReleaseModifiers,SendCtrlV,ReleaseModifiers,SendEnter",
            string.Join(",", sender.Calls),
            "Enter açıkken gönderim sırası");

        AssertEqual("eski pano metni", clipboard.CurrentText, "Önceki pano geri yüklenmeli");
        AssertEqual(2, clipboard.WriteHistory.Count, "Önce hedef metin, sonra eski pano yazılmalı");
        AssertEqual("https://site.com/test", clipboard.WriteHistory[0], "İlk yazılan hedef metin");
        AssertEqual("eski pano metni", clipboard.WriteHistory[1], "Geri yüklenen pano metni");
    }

    private static async Task TestMacroExecutorWithoutEnter()
    {
        var clipboard = new FakeClipboardService("eski");
        var sender = new FakeInputSender();
        using var executor = new MacroExecutor(clipboard, sender, new BotLogger(Path.Combine(Path.GetTempPath(), "kb_unused.log")));
        executor.UpdateSettings(new AppConfig
        {
            PreserveClipboard = true,
            PasteDelayMs = 10,
            EnterDelayMs = 10,
            ClipboardRestoreDelayMs = 50
        });

        var item = new ShortcutItem
        {
            Trigger = TriggerBinding.FromMouse(MouseTriggerButton.Middle),
            Text = "sadece yapıştırılacak metin",
            PressEnter = false
        };

        await executor.ExecuteAsync(item);

        AssertEqual(
            "ReleaseModifiers,SendCtrlV",
            string.Join(",", sender.Calls),
            "Enter kapalıyken SendEnter kesinlikle çağrılmamalı");
    }

    private static async Task TestMacroExecutorClipboardGuards()
    {
        // 1) PreserveClipboard = false
        var clipboard1 = new FakeClipboardService("eski");
        var sender1 = new FakeInputSender();
        using var exec1 = new MacroExecutor(clipboard1, sender1, new BotLogger(Path.Combine(Path.GetTempPath(), "kb_unused.log")));
        exec1.UpdateSettings(new AppConfig
        {
            PreserveClipboard = false,
            PasteDelayMs = 10,
            EnterDelayMs = 10,
            ClipboardRestoreDelayMs = 50
        });

        await exec1.ExecuteAsync(new ShortcutItem { Text = "yeni", PressEnter = false });
        AssertEqual("yeni", clipboard1.CurrentText, "Pano koruma kapalıyken yeni metin panoda kalmalı");
        AssertEqual(1, clipboard1.WriteHistory.Count, "Tek yazma yapılmalı");

        // 2) Harici pano değişimi varsa eski panoyu ezme
        var clipboard2 = new FakeClipboardService("eski")
        {
            SimulateExternalChangeAfterFirstWrite = true
        };
        var sender2 = new FakeInputSender();
        using var exec2 = new MacroExecutor(clipboard2, sender2, new BotLogger(Path.Combine(Path.GetTempPath(), "kb_unused.log")));
        exec2.UpdateSettings(new AppConfig
        {
            PreserveClipboard = true,
            PasteDelayMs = 10,
            EnterDelayMs = 10,
            ClipboardRestoreDelayMs = 50
        });

        await exec2.ExecuteAsync(new ShortcutItem { Text = "yeni", PressEnter = false });
        AssertEqual("harici-kopya", clipboard2.CurrentText, "Başka uygulama panoyu değiştirdiyse üzerine yazılmamalı");
    }

    private static void TestStartupCommandFormatting()
    {
        var mgr = new RegistryStartupManager();
        var cmd = mgr.BuildStartupCommand(@"C:\Program Files\Kisayol Bot\KisayolBot.exe");
        AssertEqual("\"C:\\Program Files\\Kisayol Bot\\KisayolBot.exe\" --minimized", cmd, "Başlangıç komutu tırnaklı ve --minimized içermeli");
    }

    private static void TestTurkishQKeyboard()
    {
        var eNeighbors = TurkishQKeyboard.GetNeighbors('e');
        Assert(eNeighbors.Contains('w') && eNeighbors.Contains('r') && eNeighbors.Contains('d') && eNeighbors.Contains('s'),
            "e tuşunun komşuları w, r, d, s içermeli");

        var iDotlessNeighbors = TurkishQKeyboard.GetNeighbors('ı');
        Assert(iDotlessNeighbors.Contains('u') && iDotlessNeighbors.Contains('o') && iDotlessNeighbors.Contains('j') && iDotlessNeighbors.Contains('k'),
            "ı tuşunun komşuları u, o, j, k içermeli");

        var sCedillaNeighbors = TurkishQKeyboard.GetNeighbors('ş');
        Assert(sCedillaNeighbors.Contains('l') && sCedillaNeighbors.Contains('i') && sCedillaNeighbors.Contains('p'),
            "ş tuşunun komşuları l, i, p içermeli");

        var oUmlautNeighbors = TurkishQKeyboard.GetNeighbors('ö');
        Assert(oUmlautNeighbors.Contains('m') && oUmlautNeighbors.Contains('ç') && oUmlautNeighbors.Contains('l'),
            "ö tuşunun komşuları m, ç, l içermeli");

        var cCedillaNeighbors = TurkishQKeyboard.GetNeighbors('ç');
        Assert(cCedillaNeighbors.Contains('ö') && cCedillaNeighbors.Contains('ş') && cCedillaNeighbors.Contains('l') && cCedillaNeighbors.Contains('.'),
            "ç tuşunun komşuları ö, ş, l, . içermeli");

        var aNeighbors = TurkishQKeyboard.GetNeighbors('a');
        Assert(aNeighbors.Contains('q') && aNeighbors.Contains('w') && aNeighbors.Contains('s') && aNeighbors.Contains('z'),
            "a tuşunun komşuları q, w, s, z içermeli");

        var iDottedUpperNeighbors = TurkishQKeyboard.GetNeighbors('İ');
        Assert(iDottedUpperNeighbors.Contains('ş') && iDottedUpperNeighbors.Contains('ğ') && iDottedUpperNeighbors.Contains('ü'),
            "İ (büyük noktalı) Türkçe küçültme ile doğru komşuları bulmalı");

        var rng = new Random(42);
        var upperNeighbor = TurkishQKeyboard.GetRandomNeighbor('İ', rng);
        Assert(upperNeighbor.HasValue && char.IsUpper(upperNeighbor.Value), "Büyük hedef harf için büyük komşu dönmeli");
    }

    private static void TestRandomSentenceSelector()
    {
        var sentences = Enumerable.Range(1, 15).Select(i => $"Cümle {i}").ToList();
        var item = new ShortcutItem
        {
            Id = "rand-test-15",
            RandomMode = true,
            RepeatCooldown = 10,
            RandomSentences = sentences
        };

        var selector = new RandomSentenceSelector(new Random(12345));
        var picks = new List<string>(200);
        for (var i = 0; i < 200; i++)
        {
            var picked = selector.SelectNext(item);
            Assert(!string.IsNullOrEmpty(picked), "Seçilen cümle boş olmamalı");
            picks.Add(picked!);
        }

        // Her ardışık 11'li pencerede (1 seçilen + 10 bekleme) tüm cümleler benzersiz olmalı
        for (var i = 0; i <= picks.Count - 11; i++)
        {
            var window = picks.Skip(i).Take(11).ToList();
            AssertEqual(11, window.Distinct(StringComparer.Ordinal).Count(),
                $"Pencere {i}..{i + 10} içinde 10 yazı bekleme kuralı ihlal edildi");
        }

        // 11. yazıda (indeks 11, arada 10 yazı geçtikten sonra) her zaman ilk yazılan cümlenin (picks[i]) zorla seçilmediğini doğrula
        var immediateReappearanceCount = 0;
        for (var i = 0; i < picks.Count - 11; i++)
        {
            if (picks[i + 11] == picks[i])
            {
                immediateReappearanceCount++;
            }
        }

        Assert(immediateReappearanceCount < 100,
            $"11. yazıda ilk cümle deterministik döngü gibi sürekli seçiliyor ({immediateReappearanceCount}/189)");

        // Daha büyük koşuda aynı cümlenin bekleme dolduktan sonra gerçekten tekrar seçilebildiğini doğrula
        var repeatedCount = picks.Count - picks.Distinct(StringComparer.Ordinal).Count();
        Assert(repeatedCount > 100, "Cümleler bekleme süresi dolduktan sonra tekrar seçilebilmeli");

        // Az cümle kenar durumu: 4 cümle, cooldown = 10 -> etkin cooldown 3 olmalı
        var smallItem = new ShortcutItem
        {
            Id = "rand-test-4",
            RandomMode = true,
            RepeatCooldown = 10,
            RandomSentences = ["A", "B", "C", "D"]
        };
        var smallPicks = new List<string>(40);
        for (var i = 0; i < 40; i++)
        {
            smallPicks.Add(selector.SelectNext(smallItem)!);
        }

        for (var i = 0; i <= smallPicks.Count - 4; i++)
        {
            var w = smallPicks.Skip(i).Take(4).ToList();
            AssertEqual(4, w.Distinct(StringComparer.Ordinal).Count(), "4 cümlelik listede ardışık 4 seçim benzersiz olmalı");
        }

        // Tek cümle kenar durumu
        var singleItem = new ShortcutItem
        {
            Id = "rand-test-1",
            RandomMode = true,
            RepeatCooldown = 10,
            RandomSentences = ["Tek cümle"]
        };
        AssertEqual("Tek cümle", selector.SelectNext(singleItem), "Tek cümle doğrudan dönmeli");
    }

    private static void TestHumanTypingPlanner()
    {
        var planner = new HumanTypingPlanner();
        const string sample = "Merhaba, bugün nasılsınız? Çok güzel bir gün.";

        // 1) enableTypos = false: %100 birebir aynı çıktı ve insan hızı gecikmeleri
        var cleanSteps = planner.BuildPlan(sample, enableTypos: false, new Random(77));
        AssertEqual(sample, HumanTypingPlanner.SimulateSteps(cleanSteps), "Hatasız modda çıktı hedefle birebir aynı olmalı");
        Assert(cleanSteps.All(s => s.Kind == TypingStepKind.TypeChar), "Hatasız modda Backspace olmamalı");
        Assert(cleanSteps.All(s => s.DelayBeforeMs >= 35), "İnsan hızı gecikmeleri pozitif ve >= 35ms olmalı");

        // 2) enableTypos = true: hızlı düzeltme + çoklu hata sonrası kelime silip baştan yazma
        var sawQuickCorrection = false;
        var sawMultiBackspaceErase = false;
        const string longSample = "Bugün bilgisayar başında çalışırken gerçekten çok güzel sohbetler yaptık arkadaşlar.";

        for (var seed = 1; seed <= 80; seed++)
        {
            var steps = planner.BuildPlan(longSample, enableTypos: true, new Random(seed));
            var consecutiveBackspaces = 0;
            var maxBackspaces = 0;
            foreach (var s in steps)
            {
                if (s.Kind == TypingStepKind.Backspace)
                {
                    consecutiveBackspaces++;
                    if (consecutiveBackspaces > maxBackspaces)
                    {
                        maxBackspaces = consecutiveBackspaces;
                    }
                }
                else if (s.Kind == TypingStepKind.TypeChar)
                {
                    consecutiveBackspaces = 0;
                }
            }

            if (maxBackspaces == 1)
            {
                sawQuickCorrection = true;
            }
            if (maxBackspaces >= 2)
            {
                sawMultiBackspaceErase = true;
            }

            if (sawQuickCorrection && sawMultiBackspaceErase)
            {
                break;
            }
        }

        Assert(sawQuickCorrection || sawMultiBackspaceErase, "Hatalı modda düzeltme (Backspace) olayları üretilmeli");
        Assert(sawMultiBackspaceErase, "Çoklu hata sonrası kelimeyi silip baştan yazma (>=2 Backspace) üretilmeli");

        // 3) Hata olarak basılan her karakter, gerçek Türkçe Q komşular kümesinde yer almalı
        var trCulture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        const string wordsOnly = "merhaba arkadaslar nasilsiniz";
        var allAllowedChars = new HashSet<char>(wordsOnly);
        foreach (var ch in wordsOnly.Where(char.IsLetter))
        {
            foreach (var n in TurkishQKeyboard.GetNeighbors(ch))
            {
                allAllowedChars.Add(n);
                allAllowedChars.Add(char.ToUpper(n, trCulture));
            }
        }

        for (var seed = 1; seed <= 40; seed++)
        {
            var steps = planner.BuildPlan(wordsOnly, enableTypos: true, new Random(seed));
            foreach (var step in steps.Where(s => s.Kind == TypingStepKind.TypeChar))
            {
                Assert(allAllowedChars.Contains(step.Character),
                    $"Üretilen karakter '{step.Character}' hedef metinde veya Türkçe Q komşularında yok (seed={seed})");
            }
        }

        // 4) URL segmentlerinde kalıcı yazım hatası olmamalı
        const string urlSentence = "https://example.com/ornek-sayfa";
        for (var seed = 1; seed <= 50; seed++)
        {
            var urlSteps = planner.BuildPlan(urlSentence, enableTypos: true, new Random(seed));
            var simulated = HumanTypingPlanner.SimulateSteps(urlSteps);
            AssertEqual(urlSentence, simulated, $"URL kalıcı hatayla bozulmamalı (seed={seed})");
        }
    }

    private static async Task TestMacroExecutorRandomMode()
    {
        var clipboard = new FakeClipboardService("dokunma");
        var sender1 = new FakeInputSender();
        using var exec1 = new MacroExecutor(
            clipboard,
            sender1,
            new BotLogger(Path.Combine(Path.GetTempPath(), "kb_unused.log")),
            new RandomSentenceSelector(new Random(5)),
            new HumanTypingPlanner(),
            new Random(5));
        exec1.UpdateSettings(new AppConfig { PasteDelayMs = 10, EnterDelayMs = 10, ClipboardRestoreDelayMs = 50 });

        await exec1.ExecuteAsync(new ShortcutItem
        {
            Id = "rm-enter",
            RandomMode = true,
            RandomSentences = ["Selam"],
            HumanTyposEnabled = false,
            PressEnter = true
        });

        Assert(!sender1.Calls.Contains("SendCtrlV"), "Rastgele modda SendCtrlV çağrılmamalı");
        AssertEqual("Selam", sender1.TypedText, "Rastgele modda karakterler Unicode ile yazılmalı");
        Assert(sender1.Calls.Last() == "SendEnter", "PressEnter=true iken sonda SendEnter çağrılmalı");
        AssertEqual("dokunma", clipboard.CurrentText, "Rastgele mod panoyu değiştirmemeli");

        var sender2 = new FakeInputSender();
        using var exec2 = new MacroExecutor(
            clipboard,
            sender2,
            new BotLogger(Path.Combine(Path.GetTempPath(), "kb_unused.log")),
            new RandomSentenceSelector(new Random(5)),
            new HumanTypingPlanner(),
            new Random(5));
        exec2.UpdateSettings(new AppConfig { PasteDelayMs = 10, EnterDelayMs = 10, ClipboardRestoreDelayMs = 50 });

        await exec2.ExecuteAsync(new ShortcutItem
        {
            Id = "rm-no-enter",
            RandomMode = true,
            RandomSentences = ["Test"],
            HumanTyposEnabled = false,
            PressEnter = false
        });

        Assert(!sender2.Calls.Contains("SendCtrlV"), "Rastgele modda SendCtrlV çağrılmamalı");
        Assert(!sender2.Calls.Contains("SendEnter"), "PressEnter=false iken SendEnter çağrılmamalı");
        AssertEqual("Test", sender2.TypedText, "Rastgele modda karakterler Unicode ile yazılmalı");
    }

    private static void TestConfigStoreRandomFields()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "KisayolBot_TestRand_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var path = Path.Combine(tempDir, "config.json");
            var store = new ConfigStore(path);

            var cfg = new AppConfig
            {
                Shortcuts =
                [
                    new ShortcutItem
                    {
                        Id = "r1",
                        Name = "Rastgele",
                        Trigger = TriggerBinding.FromKeyboard(0x78),
                        Text = "Merhaba",
                        PressEnter = true,
                        Enabled = true,
                        RandomMode = true,
                        RepeatCooldown = 10,
                        HumanTyposEnabled = true,
                        RandomSentences = ["Merhaba", "Selam şğüıİöç", "İyi günler"]
                    }
                ]
            };

            store.Save(cfg);
            var loaded = store.Load();
            AssertEqual(1, loaded.Shortcuts.Count, "Shortcut sayısı");
            var item = loaded.Shortcuts[0];
            AssertEqual(true, item.RandomMode, "RandomMode");
            AssertEqual(10, item.RepeatCooldown, "RepeatCooldown");
            AssertEqual(true, item.HumanTyposEnabled, "HumanTyposEnabled");
            AssertEqual(3, item.RandomSentences.Count, "RandomSentences sayısı");
            AssertEqual("Selam şğüıİöç", item.RandomSentences[1], "Türkçe karakterler korunmalı");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FakeClipboardService : IClipboardService
    {
        private uint _sequence = 10;

        public FakeClipboardService(string? initialText)
        {
            CurrentText = initialText;
        }

        public string? CurrentText { get; private set; }
        public List<string> WriteHistory { get; } = new();
        public bool SimulateExternalChangeAfterFirstWrite { get; set; }

        public uint GetSequenceNumber() => _sequence;

        public ClipboardSnapshot? TryReadText() =>
            CurrentText is null ? null : new ClipboardSnapshot(CurrentText);

        public bool TryWriteText(string text, out uint sequenceAfterWrite)
        {
            CurrentText = text;
            WriteHistory.Add(text);
            _sequence++;
            sequenceAfterWrite = _sequence;

            if (SimulateExternalChangeAfterFirstWrite && WriteHistory.Count == 1)
            {
                CurrentText = "harici-kopya";
                _sequence++;
            }

            return true;
        }
    }

    private sealed class FakeInputSender : IInputSender
    {
        private readonly System.Text.StringBuilder _typed = new();

        public List<string> Calls { get; } = new();
        public string TypedText => _typed.ToString();

        public void ReleaseModifiers() => Calls.Add(nameof(ReleaseModifiers));
        public void SendCtrlV() => Calls.Add(nameof(SendCtrlV));
        public void SendEnter() => Calls.Add(nameof(SendEnter));

        public void SendUnicodeChar(char ch)
        {
            Calls.Add($"Char:{ch}");
            _typed.Append(ch);
        }

        public void SendBackspace()
        {
            Calls.Add("Backspace");
            if (_typed.Length > 0)
            {
                _typed.Length--;
            }
        }
    }
}
