// Wake Word Maker for Windows: makes openWakeWord wake word models on this PC, no GitHub.
// The training runs in the app's own WSL Ubuntu ("WakeWordMaker") with the same scripts as the GitHub workflow
// (scripts/local.sh drives them; they're built into this .exe and copied out at start).
//
// Built by windows/build.ps1 with Windows' own C# compiler (.NET Framework 4.8, C# 5): no SDK, nothing to install.
// So: no string interpolation, no ?. and no => members in this file.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("Wake Word Maker")]
[assembly: AssemblyProduct("Wake Word Maker")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace WakeWordMaker
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app = new Application();
            app.Resources = (ResourceDictionary)XamlReader.Parse(Ui.Styles);
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(e.Exception.Message, "Wake Word Maker", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            app.Run(new MainWindow());
        }
    }

    // ---------------------------------------------------------------- where things are
    static class Paths
    {
        public static readonly string AppDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WakeWordMaker");
        public static readonly string Scripts = Path.Combine(AppDir, "scripts");
        public static readonly string Distro = Path.Combine(AppDir, "distro");
        public static readonly string Docs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Wake Word Maker");
        public static readonly string Voice = Path.Combine(Docs, "my-voice");
        public static readonly string Listen = Path.Combine(Docs, "listen");

        // C:\Users\x\file -> /mnt/c/Users/x/file
        public static string ToLinux(string win)
        {
            string full = Path.GetFullPath(win);
            return "/mnt/" + char.ToLowerInvariant(full[0]) + full.Substring(2).Replace('\\', '/');
        }

        // copies the scripts built into the .exe next to it (they're overwritten on every start)
        public static void ExtractScripts()
        {
            Directory.CreateDirectory(Scripts);
            var asm = Assembly.GetExecutingAssembly();
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith("scripts/")) continue;
                using (Stream s = asm.GetManifestResourceStream(name))
                using (var f = File.Create(Path.Combine(Scripts, name.Substring(8))))
                    s.CopyTo(f);
            }
        }
    }

    // ---------------------------------------------------------------- phrase rules (same as the scripts)
    static class Phrase
    {
        public static string Key(string text)  // "Hey Gladdos" -> "hey_gladdos"
        {
            return Regex.Replace(text.ToLowerInvariant().Replace("'", ""), "[^a-z0-9]+", "_").Trim('_');
        }

        public static List<string> Split(string text)
        {
            return text.Split(',').Select(p => p.Trim()).Where(p => Key(p).Length > 0).ToList();
        }

        public static string SafeFolder(string text)
        {
            string s = new string(text.Trim().Where(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0).ToArray());
            return s.Length > 0 ? s : "wake word";
        }

        // the my-voice folder for any of these spellings, or null
        public static string VoiceFolder(IEnumerable<string> spellings)
        {
            if (!Directory.Exists(Paths.Voice)) return null;
            var keys = new HashSet<string>(spellings.Select(Key));
            foreach (string d in Directory.GetDirectories(Paths.Voice))
                if (keys.Contains(Key(Path.GetFileName(d)))) return d;
            return null;
        }

        static readonly string[] AudioExt = { ".wav", ".m4a", ".mp3", ".ogg", ".flac", ".aac", ".wma", ".opus", ".3gp", ".amr", ".mp4" };

        public static List<string> Audio(string folder)
        {
            if (folder == null || !Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder).Where(f => AudioExt.Contains(Path.GetExtension(f).ToLowerInvariant()))
                            .OrderBy(f => f).ToList();
        }

        public static int AudioFiles(string folder)
        {
            return Audio(folder).Count;
        }
    }

    // ---------------------------------------------------------------- WSL
    static class Wsl
    {
        public const string DistroName = "WakeWordMaker";
        const string RootfsBase = "https://cloud-images.ubuntu.com/wsl/releases/24.04/current/";
        const string Rootfs = "ubuntu-noble-wsl-amd64-wsl.rootfs.tar.gz";
        static readonly string Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");

        // Windows command-line quoting (what wsl.exe --exec hands to Linux as separate arguments)
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in a)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') sb.Append('\\', slashes * 2 + 1).Append('"');
                else sb.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            sb.Append('\\', slashes * 2).Append('"');
            return sb.ToString();
        }

        public static Task<int> Run(string args, Action<string> onLine, int timeoutMs = 0)
        {
            var tcs = new TaskCompletionSource<int>();
            var psi = new ProcessStartInfo(Exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;  // closed right away: without WSL, Windows' stub waits for a key press
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.EnvironmentVariables["WSL_UTF8"] = "1";  // wsl.exe's own messages in UTF-8 too
            var p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            DataReceivedEventHandler h = (s, e) => { if (e.Data != null && onLine != null) onLine(e.Data.Replace("\0", "")); };
            p.OutputDataReceived += h;
            p.ErrorDataReceived += h;
            p.Exited += (s, e) => { p.WaitForExit(); tcs.TrySetResult(p.ExitCode); p.Dispose(); };
            try
            {
                p.Start();
            }
            catch (Exception ex)
            {
                if (onLine != null) onLine(ex.Message);
                tcs.TrySetResult(-1);
                return tcs.Task;
            }
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (timeoutMs > 0)
                Task.Delay(timeoutMs).ContinueWith(t =>
                {
                    if (tcs.Task.IsCompleted) return;
                    try { p.Kill(); } catch (Exception) { }
                    tcs.TrySetResult(-2);
                });
            return tcs.Task;
        }

        public static async Task<string> Output(string args)
        {
            var sb = new StringBuilder();
            await Run(args, l => { lock (sb) sb.AppendLine(l); }, 30000);
            return sb.ToString();
        }

        public static bool Exists { get { return File.Exists(Exe); } }

        public static async Task<bool> Installed()
        {
            // Look for the files only: on Windows 11 even "wsl --version" starts installing WSL when it's missing.
            // The modern WSL lives in Program Files; the old built-in one (WSL 1 era) doesn't, and needs the update too.
            if (!Exists) return false;
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            await Task.Yield();
            return File.Exists(Path.Combine(pf, "WSL", "wslservice.exe")) || File.Exists(Path.Combine(pf, "WSL", "wsl.exe"));
        }

        public static async Task<bool> HasDistro()
        {
            string list = await Output("-l -q");
            return list.Split('\n').Any(l => l.Trim() == DistroName);
        }

        public static async Task<bool> FileExists(string linuxPath)
        {
            return await Run("-d " + DistroName + " -u root --exec test -f " + linuxPath, null, 60000) == 0;  // the first call starts WSL's Linux, which takes a few seconds
        }

        // checks .tools_ok, .data_ok, and WSL NVIDIA GPU in a single WSL call
        public static async Task<bool[]> ProbeState()
        {
            string script = "test -f /root/wakeword/.tools_ok && echo T; test -f /root/wakeword/.data_ok && echo D; test -x /usr/lib/wsl/lib/nvidia-smi && /usr/lib/wsl/lib/nvidia-smi -L >/dev/null 2>&1 && echo G";
            string outp = await Output("-d " + DistroName + " -u root --exec sh -c " + Quote(script));
            var lines = new HashSet<string>(outp.Split('\n').Select(l => l.Trim()));
            return new[] { lines.Contains("T"), lines.Contains("D"), lines.Contains("G") };
        }

        // runs scripts/local.sh in its own session (so "stop" can end everything it started)
        public static Task<int> Job(Action<string> onLine, params string[] args)
        {
            string cmd = "-d " + DistroName + " -u root --exec setsid -w bash " +
                         Quote(Paths.ToLinux(Path.Combine(Paths.Scripts, "local.sh")));
            foreach (string a in args) cmd += " " + Quote(a);
            return Run(cmd, onLine);
        }

        public static Task Stop()
        {
            return Run("-d " + DistroName + " -u root --exec bash " +
                       Quote(Paths.ToLinux(Path.Combine(Paths.Scripts, "local.sh"))) + " stop", null);
        }

        // WSL itself: needs an admin "Yes" and a restart
        public static bool InstallWsl()
        {
            try
            {
                var psi = new ProcessStartInfo(Exe, "--install --no-distribution");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                var p = Process.Start(psi);
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            catch (Exception)
            {
                return false;  // the "Yes" was refused
            }
        }

        // the app's own Ubuntu: Canonical's official WSL image, checked against its SHA256SUMS
        public static async Task InstallDistro(Action<string> say, Action<double> progress)
        {
            Directory.CreateDirectory(Paths.AppDir);
            string tar = Path.Combine(Paths.AppDir, Rootfs);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var web = new WebClient())
            {
                say("Checking Ubuntu's download list");
                string sums = await web.DownloadStringTaskAsync(RootfsBase + "SHA256SUMS");
                string line = sums.Split('\n').FirstOrDefault(l => l.TrimEnd().EndsWith(Rootfs));
                if (line == null) throw new Exception("Ubuntu's download list doesn't have " + Rootfs);
                string want = line.Split(' ')[0].Trim().ToLowerInvariant();

                if (!File.Exists(tar) || Sha256(tar) != want)
                {
                    say("Downloading Ubuntu (about 350 MB)");
                    web.DownloadProgressChanged += (s, e) =>
                    {
                        if (e.TotalBytesToReceive > 0) progress((double)e.BytesReceived / e.TotalBytesToReceive);
                    };
                    await web.DownloadFileTaskAsync(RootfsBase + Rootfs, tar);
                    say("Checking the download");
                    string got = await Task.Run(() => Sha256(tar));
                    if (got != want) { File.Delete(tar); throw new Exception("The Ubuntu download was damaged; please try again."); }
                }
            }
            say("Setting up Ubuntu for the maker");
            progress(-1);
            Directory.CreateDirectory(Paths.Distro);
            var log = new StringBuilder();
            int code = await Run("--import " + DistroName + " " + Quote(Paths.Distro) + " " + Quote(tar) + " --version 2",
                                 l => log.AppendLine(l));
            if (code != 0) throw new Exception("WSL couldn't set up Ubuntu:\n" + log.ToString().Trim());
            File.Delete(tar);
        }

        static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }
    }

    // ---------------------------------------------------------------- microphone (Windows' MCI, no extra parts)
    static class Mic
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendString(string command, StringBuilder ret, int retLength, IntPtr callback);

        static bool open;

        static void Send(string cmd)
        {
            int err = mciSendString(cmd, null, 0, IntPtr.Zero);
            if (err != 0) throw new Exception("The microphone didn't respond (error " + err + "). Is one plugged in and allowed in Windows' privacy settings?");
        }

        public static void Start()
        {
            if (open) Cancel();
            Send("open new type waveaudio alias wwrec");
            open = true;
            Send("set wwrec bitspersample 16 channels 1 samplespersec 16000 bytespersec 32000 alignment 2");
            Send("record wwrec");
        }

        public static void Save(string path)
        {
            Send("stop wwrec");
            Send("save wwrec \"" + path + "\"");
            Cancel();
        }

        public static void Cancel()
        {
            mciSendString("close wwrec", null, 0, IntPtr.Zero);
            open = false;
        }
    }

    // ---------------------------------------------------------------- the window
    public class MainWindow : Window
    {
        // state
        bool wslOk, distroOk, toolsOk, dataOk, busy;
        Func<Task> stopJob;

        // pages
        readonly Border content = new Border();
        readonly Dictionary<string, ToggleButton> nav = new Dictionary<string, ToggleButton>();
        FrameworkElement setupPage, makePage, voicePage;

        // job panel (shared by every page)
        readonly TextBlock jobTitle = Ui.Text("", 15, true);
        readonly TextBlock jobStep = Ui.Text("", 13);
        readonly TextBlock jobTime = Ui.Text("", 12);
        readonly ProgressBar jobBar = new ProgressBar { Height = 6, Maximum = 1 };
        readonly Button stopButton = Ui.Button("Stop", false);
        readonly TextBox log = new TextBox();
        readonly Border jobPanel = new Border();
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        DateTime jobStart;

        // setup page
        readonly StackPanel setupRows = new StackPanel();
        readonly Button setupButton = Ui.Button("Set up everything", true);
        readonly Button removeButton = Ui.Button("Remove", false);
        readonly TextBlock setupNote = Ui.Text("", 13);

        // make page
        readonly TextBox phraseBox = Ui.Input("Hey Destroyer");
        readonly TextBox ignoreBox = Ui.Input("");
        readonly ComboBox sizeBox = new ComboBox();
        readonly TextBlock voiceNote = Ui.Text("", 12);
        readonly Button listenButton = Ui.Button("Listen first", false);
        readonly Button makeButton = Ui.Button("Make the wake word", true);
        readonly StackPanel results = new StackPanel();

        // voice page
        readonly TextBox recPhraseBox = Ui.Input("Hey Destroyer");
        readonly TextBlock recPrompt = Ui.Text("", 26, true);
        readonly TextBlock recCount = Ui.Text("", 13);
        readonly Button recButton = Ui.Button("Start recording", true);
        readonly WrapPanel takes = new WrapPanel();
        readonly DispatcherTimer recTimer = new DispatcherTimer();
        int recPhase;  // 0 idle, 1 get ready, 2 recording
        const int RecGoal = 40;

        SoundPlayer player;

        public MainWindow()
        {
            Title = "Wake Word Maker";
            Width = 1040;
            Height = 760;
            MinWidth = 820;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Brush("#F4F5FA");
            FontFamily = new FontFamily("Segoe UI");
            try { Paths.ExtractScripts(); }
            catch (Exception ex) { MessageBox.Show("Couldn't unpack the maker's scripts: " + ex.Message); }

            setupPage = BuildSetup();
            makePage = BuildMake();
            voicePage = BuildVoice();

            var side = new StackPanel { Margin = new Thickness(16, 20, 16, 20) };
            var logo = Ui.Text("Wake Word\nMaker", 22, true);
            logo.Foreground = Ui.Brush("#FFFFFF");
            logo.Margin = new Thickness(8, 0, 0, 28);
            side.Children.Add(logo);
            side.Children.Add(NavButton("setup", "1   Setup"));
            side.Children.Add(NavButton("make", "2   Make a wake word"));
            side.Children.Add(NavButton("voice", "3   Record my voice"));
            var sideNote = Ui.Text("Everything stays on this PC.", 12);
            sideNote.Foreground = Ui.Brush("#C9C3FF");
            sideNote.Margin = new Thickness(8, 28, 0, 0);
            side.Children.Add(sideNote);
            var sideBorder = new Border { Background = Ui.Brush("#4B3FC2"), Child = side, Width = 230 };

            BuildJobPanel();
            var right = new DockPanel();
            DockPanel.SetDock(jobPanel, Dock.Bottom);
            right.Children.Add(jobPanel);
            right.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            var root = new DockPanel();
            DockPanel.SetDock(sideBorder, Dock.Left);
            root.Children.Add(sideBorder);
            root.Children.Add(right);
            Content = root;

            clock.Tick += (s, e) => { jobTime.Text = Elapsed(); };
            recTimer.Tick += RecTick;
            Loaded += async (s, e) => { ShowPage("setup"); await Refresh(); if (Ready) ShowPage("make"); };
            Closing += OnClosing;
        }

        bool Ready { get { return wslOk && distroOk && toolsOk && dataOk; } }

        ToggleButton NavButton(string key, string text)
        {
            var b = new ToggleButton { Content = text, Style = (Style)Application.Current.Resources["Nav"] };
            // Checked, not Click: screen readers and other accessibility tools toggle it without a click
            b.Checked += (s, e) => ShowPage(key);
            b.Unchecked += (s, e) => { if (page == key) b.IsChecked = true; };  // the open page stays selected
            nav[key] = b;
            return b;
        }

        string page;

        void ShowPage(string key)
        {
            if (page == key) return;
            page = key;
            foreach (var kv in nav) kv.Value.IsChecked = kv.Key == key;
            content.Child = key == "setup" ? setupPage : key == "make" ? makePage : voicePage;
            if (key == "make") UpdateVoiceNote();
            if (key == "voice") LoadTakes();
        }

        // ------------------------------------------------------------ job panel
        void BuildJobPanel()
        {
            log.IsReadOnly = true;
            log.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            log.FontSize = 12;
            log.Height = 180;
            log.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            log.TextWrapping = TextWrapping.NoWrap;
            log.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            stopButton.Click += async (s, e) =>
            {
                stopButton.IsEnabled = false;
                jobStep.Text = "Stopping…";
                if (stopJob != null) await stopJob();
            };
            var top = new DockPanel();
            DockPanel.SetDock(stopButton, Dock.Right);
            top.Children.Add(stopButton);
            var titles = new StackPanel();
            titles.Children.Add(jobTitle);
            titles.Children.Add(jobStep);
            top.Children.Add(titles);
            var details = new Expander { Header = "Details", Content = log, Margin = new Thickness(0, 8, 0, 0) };
            var stack = new StackPanel();
            stack.Children.Add(top);
            jobBar.Margin = new Thickness(0, 10, 0, 4);
            stack.Children.Add(jobBar);
            stack.Children.Add(jobTime);
            stack.Children.Add(details);
            jobPanel.Child = stack;
            jobPanel.Background = Brushes.White;
            jobPanel.BorderBrush = Ui.Brush("#E2E4EE");
            jobPanel.BorderThickness = new Thickness(0, 1, 0, 0);
            jobPanel.Padding = new Thickness(28, 14, 28, 14);
            jobPanel.Visibility = Visibility.Collapsed;
        }

        string Elapsed()
        {
            var t = DateTime.Now - jobStart;
            return "Running for " + (t.TotalHours >= 1 ? (int)t.TotalHours + " h " : "") + t.Minutes + " min " + t.Seconds + " s";
        }

        void Log(string line)
        {
            const int MaxChars = 200000;
            if (log.Text.Length > MaxChars)
            {
                int cut = log.Text.IndexOf('\n', log.Text.Length / 2);
                log.Text = cut >= 0 ? log.Text.Substring(cut + 1) : "";
            }
            log.AppendText(line + "\n");
            log.ScrollToEnd();
        }

        void BeginJob(string title)
        {
            busy = true;
            jobTitle.Text = title;
            jobStep.Text = "Starting…";
            jobBar.IsIndeterminate = true;
            jobBar.Value = 0;
            jobPanel.Visibility = Visibility.Visible;
            stopButton.IsEnabled = true;
            stopButton.Visibility = Visibility.Visible;
            log.Clear();
            jobStart = DateTime.Now;
            jobTime.Text = Elapsed();
            clock.Start();
            UpdateButtons();
        }

        void EndJob(string message)
        {
            busy = false;
            stopJob = null;
            clock.Stop();
            jobBar.IsIndeterminate = false;
            jobStep.Text = message;
            stopButton.Visibility = Visibility.Collapsed;
            UpdateButtons();
        }

        // runs local.sh; returns (exit code, error message from ##ERROR or "")
        async Task<string[]> RunScript(Action<string, string> onTag, params string[] args)
        {
            string error = "";
            stopJob = Wsl.Stop;
            int code = await Wsl.Job(line => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (line.StartsWith("##"))
                {
                    int sp = line.IndexOf(' ');
                    string tag = sp > 0 ? line.Substring(2, sp - 2) : line.Substring(2);
                    string rest = sp > 0 ? line.Substring(sp + 1) : "";
                    if (tag == "STEP")
                    {
                        int sp2 = rest.IndexOf(' ');
                        if (sp2 > 0)
                        {
                            string frac = rest.Substring(0, sp2);
                            string[] nm = frac.Split('/');
                            double cur, total;
                            jobStep.Text = "Step " + frac + ": " + rest.Substring(sp2 + 1);
                            if (nm.Length == 2 && double.TryParse(nm[0], out cur) && double.TryParse(nm[1], out total) && total > 0)
                            {
                                jobBar.IsIndeterminate = false;
                                jobBar.Value = Math.Max(0, Math.Min(1, (cur - 1) / total));
                            }
                        }
                        else if (rest.Length > 0) jobStep.Text = rest;
                    }
                    else if (tag == "ERROR") error = rest;
                    else if (tag == "INFO") Log("• " + rest);
                    if (onTag != null) onTag(tag, rest);
                }
                else Log(line);
            })), args);
            await Dispatcher.InvokeAsync(() => { });  // let the last lines arrive
            return new[] { code.ToString(), error };
        }

        // ------------------------------------------------------------ setup page
        FrameworkElement BuildSetup()
        {
            var page = Ui.Page("Setup", "Done once. Afterwards everything works offline, except the first download.");
            var card = Ui.Card();
            var stack = new StackPanel();
            stack.Children.Add(setupRows);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
            buttons.Children.Add(setupButton);
            stack.Children.Add(buttons);
            setupNote.Margin = new Thickness(0, 12, 0, 0);
            setupNote.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(setupNote);
            card.Child = stack;
            page.Children.Add(card);

            var specs = Ui.Card();
            var sp = new StackPanel();
            sp.Children.Add(Ui.Text("Recommended PC", 15, true));
            sp.Children.Add(Ui.Para("• An NVIDIA graphics card (strongly recommended: without one, a 'best' run can take 12 hours or more)\n" +
                                    "• About 30 GB free disk space\n• 16 GB of memory or more\n• Windows 10 (2004 or newer) or Windows 11"));
            specs.Child = sp;
            page.Children.Add(specs);

            var remove = Ui.Card();
            var rp = new StackPanel();
            rp.Children.Add(Ui.Text("Remove the maker's Ubuntu", 15, true));
            rp.Children.Add(Ui.Para("Frees the space the training tools and data use (about 30 GB). Your wake words and recordings in Documents\\Wake Word Maker stay."));
            removeButton.HorizontalAlignment = HorizontalAlignment.Left;
            removeButton.Margin = new Thickness(0, 10, 0, 0);
            removeButton.Click += async (s, e) => await RemoveDistro();
            rp.Children.Add(removeButton);
            remove.Child = rp;
            page.Children.Add(remove);

            setupButton.Click += async (s, e) => await SetupAll();
            return Ui.Wrap(page);
        }

        void SetupRow(string title, string detail, bool done)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            var mark = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
                Background = done ? Ui.Brush("#2E9E6B") : Ui.Brush("#E2E4EE"),
                Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = done ? "✓" : "", Foreground = Brushes.White, FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            var text = new StackPanel();
            text.Children.Add(Ui.Text(title, 14, true));
            var d = Ui.Text(detail, 12);
            d.Foreground = Ui.Brush("#5B5F73");
            d.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(d);
            row.Children.Add(text);
            setupRows.Children.Add(row);
        }

        async Task Refresh()
        {
            setupButton.IsEnabled = false;
            setupButton.Content = "Checking…";
            if (setupRows.Children.Count == 0) setupNote.Text = "Checking this PC (a few seconds)…";
            wslOk = await Wsl.Installed();
            distroOk = wslOk && await Wsl.HasDistro();
            bool nvidia;
            if (distroOk)
            {
                bool[] probe = await Wsl.ProbeState();
                toolsOk = probe[0];
                dataOk = toolsOk && probe[1];
                nvidia = probe[2];
            }
            else
            {
                toolsOk = false;
                dataOk = false;
                nvidia = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe"));
            }

            setupRows.Children.Clear();
            SetupRow("Windows Subsystem for Linux (WSL)", "Windows' own Linux part: the training tools only run on Linux. Needs an admin 'Yes' and a restart.", wslOk);
            SetupRow("Ubuntu for the maker", "The maker's own Linux, separate from anything else (about 350 MB download).", distroOk);
            SetupRow("Training tools", "Python, PyTorch, Piper voices and openWakeWord (several GB, about 15 minutes).", toolsOk);
            SetupRow("Training data", "Sounds that aren't your wake word, room echoes and background noise (about 19 GB, once).", dataOk);
            SetupRow(nvidia ? "NVIDIA graphics card found" : "No NVIDIA graphics card found",
                     nvidia ? "Training will use it, so it's much faster." : "Training still works but uses the processor: 'best' can take 12 hours or more.", nvidia);

            setupButton.Content = !wslOk ? "Install WSL" : Ready ? "All set" : "Set up everything";
            setupNote.Text = Ready ? "Ready. Go to 'Make a wake word'." :
                             !wslOk ? "Windows asks for permission, then you restart the PC and open this app again." :
                             "You can close the app during the download: it carries on where it stopped next time.";
            UpdateButtons();
        }

        async Task SetupAll()
        {
            if (busy) return;
            if (!wslOk)
            {
                setupButton.IsEnabled = false;
                bool ok = await Task.Run(() => Wsl.InstallWsl());
                setupButton.IsEnabled = true;
                if (!ok)
                {
                    MessageBox.Show(this, "WSL wasn't installed (permission refused or an error). If it says virtualization is off, turn on 'SVM' (AMD) or 'VT-x' (Intel) in the PC's BIOS.", "Wake Word Maker");
                    return;
                }
                if (MessageBox.Show(this, "WSL is installed. Windows needs a restart before it works.\n\nRestart now? (Save your work in other apps first.)",
                                    "Wake Word Maker", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    Process.Start("shutdown.exe", "/r /t 5");
                return;
            }

            BeginJob("Setting up");
            try
            {
                if (!distroOk)
                {
                    await Wsl.InstallDistro(t => jobStep.Text = t, p =>
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            jobBar.IsIndeterminate = p < 0;
                            if (p >= 0) jobBar.Value = p;
                        })));
                    distroOk = true;
                }
                if (!toolsOk)
                {
                    string[] r = await RunScript(null, "setup");
                    if (r[0] != "0") { EndJob(Failed(r, "Installing the training tools stopped.")); await Refresh(); return; }
                }
                if (!dataOk)
                {
                    jobTitle.Text = "Downloading the training data";
                    string[] r = await RunScript((tag, rest) =>
                    {
                        long bytes;
                        if (tag == "SIZE" && long.TryParse(rest, out bytes))
                        {
                            jobBar.IsIndeterminate = false;
                            jobBar.Value = Math.Min(1, bytes / 19.6e9);
                            jobStep.Text = string.Format("{0:0.0} of about 19.6 GB", bytes / 1e9);
                        }
                    }, "data");
                    if (r[0] != "0") { EndJob(Failed(r, "The download stopped; press the button again to carry on.")); await Refresh(); return; }
                }
                EndJob("Setup finished.");
            }
            catch (Exception ex)
            {
                EndJob(ex.Message);
            }
            await Refresh();
            if (Ready) ShowPage("make");
        }

        static string Failed(string[] r, string fallback)
        {
            return r[1].Length > 0 ? r[1] : fallback + " (Details shows why.)";
        }

        async Task RemoveDistro()
        {
            if (busy || !distroOk) return;
            if (MessageBox.Show(this, "Remove the maker's Ubuntu with its training tools and data (about 30 GB)?\n\nThis can't be undone; setting up again downloads everything again. Your wake words and recordings stay.",
                                "Wake Word Maker", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            BeginJob("Removing the maker's Ubuntu");
            stopButton.Visibility = Visibility.Collapsed;
            await Wsl.Run("--unregister " + Wsl.DistroName, l => Dispatcher.BeginInvoke(new Action(() => Log(l))));
            EndJob("Removed.");
            await Refresh();
        }

        // ------------------------------------------------------------ make page
        FrameworkElement BuildMake()
        {
            var page = Ui.Page("Make a wake word", "Listen first: it takes a few minutes and shows how the voices will say it.");
            var card = Ui.Card();
            var form = new StackPanel();
            form.Children.Add(Ui.Label("Wake word"));
            form.Children.Add(phraseBox);
            form.Children.Add(Ui.Hint("Several ways to spell it? Put commas between: Hey Gladdos, Hey Glad oss. Type it the way it sounds."));
            form.Children.Add(Ui.Label("Don't wake up for (optional)"));
            form.Children.Add(ignoreBox);
            form.Children.Add(Ui.Hint("Words that sound close but shouldn't wake it, e.g. Gladys, hey glad. Leave it empty if you're not sure."));
            form.Children.Add(Ui.Label("Size"));
            sizeBox.Items.Add("Quick: for trying (fastest)");
            sizeBox.Items.Add("Normal: good");
            sizeBox.Items.Add("Best: wakes up most reliably (slowest)");
            sizeBox.SelectedIndex = 2;
            sizeBox.Height = 36;
            sizeBox.FontSize = 14;
            sizeBox.HorizontalAlignment = HorizontalAlignment.Left;
            sizeBox.MinWidth = 340;
            form.Children.Add(sizeBox);
            voiceNote.Margin = new Thickness(0, 16, 0, 0);
            voiceNote.TextWrapping = TextWrapping.Wrap;
            form.Children.Add(voiceNote);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
            buttons.Children.Add(listenButton);
            makeButton.Margin = new Thickness(12, 0, 0, 0);
            buttons.Children.Add(makeButton);
            form.Children.Add(buttons);
            card.Child = form;
            page.Children.Add(card);
            page.Children.Add(results);

            phraseBox.TextChanged += (s, e) => UpdateVoiceNote();
            listenButton.Click += async (s, e) => await DoListen();
            makeButton.Click += async (s, e) => await DoMake();
            return Ui.Wrap(page);
        }

        void UpdateVoiceNote()
        {
            var spellings = Phrase.Split(phraseBox.Text);
            string folder = Phrase.VoiceFolder(spellings);
            int n = Phrase.AudioFiles(folder);
            voiceNote.Text = n > 0
                ? "🎙 " + n + " recording file(s) of your own voice will be used (Documents\\Wake Word Maker\\my-voice\\" + Path.GetFileName(folder) + ")."
                : "No recordings of your own voice for this wake word. Optional: 'Record my voice' makes it extra good at hearing you.";
        }

        void UpdateButtons()
        {
            listenButton.IsEnabled = !busy && toolsOk;
            makeButton.IsEnabled = !busy && Ready;
            setupButton.IsEnabled = !busy && !Ready;
            removeButton.IsEnabled = !busy && distroOk;
            recButton.IsEnabled = !busy || recPhase != 0;
        }

        string SizeChoice()
        {
            return sizeBox.SelectedIndex == 0 ? "quick" : sizeBox.SelectedIndex == 1 ? "normal" : "best";
        }

        async Task DoListen()
        {
            var spellings = Phrase.Split(phraseBox.Text);
            if (spellings.Count == 0) { MessageBox.Show(this, "Type a wake word made of letters first.", "Wake Word Maker"); return; }
            string dir = Path.Combine(Paths.Listen, Phrase.Key(spellings[0]));
            Directory.CreateDirectory(dir);
            results.Children.Clear();
            BeginJob("Listening: " + string.Join(", ", spellings));
            string samples = null;
            string[] r = await RunScript((tag, rest) => { if (tag == "SAMPLES") samples = rest; }, "listen", string.Join(", ", spellings), dir);
            if (r[0] == "0" && samples != null)
            {
                EndJob("Voice samples ready. Sounds wrong? Change the spelling and listen again.");
                string read = Path.Combine(dir, "how-it-is-read.txt");
                ShowSamples("How the voices say it", dir, File.Exists(read) ? "Read as:\n" + File.ReadAllText(read).Trim() : null);
            }
            else EndJob(Failed(r, "Making the samples stopped."));
        }

        async Task DoMake()
        {
            var spellings = Phrase.Split(phraseBox.Text);
            if (spellings.Count == 0) { MessageBox.Show(this, "Type a wake word made of letters first.", "Wake Word Maker"); return; }
            string name = Phrase.SafeFolder(spellings[0]);
            string dir = Path.Combine(Paths.Docs, name + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm"));
            string voice = Phrase.VoiceFolder(spellings) != null ? Paths.Voice : "-";
            results.Children.Clear();
            BeginJob("Making: " + string.Join(", ", spellings) + " (" + SizeChoice() + ")");
            string result = null;
            string[] r = await RunScript((tag, rest) => { if (tag == "RESULT") result = rest; },
                                         "train", string.Join(", ", spellings), ignoreBox.Text, SizeChoice(), voice, dir);
            if (r[0] == "0" && result != null)
            {
                EndJob("Done in " + Elapsed().Replace("Running for ", "") + ".");
                string tflite = Directory.GetFiles(dir, "*.tflite").FirstOrDefault();
                string report = Path.Combine(dir, "report.txt");
                ShowResult(dir, tflite, File.Exists(report) ? File.ReadAllText(report).Trim() : "");
            }
            else EndJob(Failed(r, "Making the wake word stopped."));
        }

        void ShowResult(string dir, string tflite, string report)
        {
            var card = Ui.Card();
            var st = new StackPanel();
            st.Children.Add(Ui.Text("Your wake word is ready", 18, true));
            st.Children.Add(Ui.Para(tflite != null ? Path.GetFileName(tflite) + " is in " + dir : dir));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 12) };
            var open = Ui.Button("Open folder", true);
            open.Click += (s, e) => Process.Start("explorer.exe", "\"" + dir + "\"");
            buttons.Children.Add(open);
            st.Children.Add(buttons);
            var rep = Ui.Para(report);
            rep.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            rep.FontSize = 12;
            st.Children.Add(rep);
            st.Children.Add(Ui.Hint("Use the .tflite in place of openWakeWord's hey_jarvis_v0.1.tflite, with its v0.5.1 melspectrogram.tflite and embedding_model.tflite (score 0.5 or more = wake word)."));
            card.Child = st;
            results.Children.Add(card);
            string samples = Path.Combine(dir, "voice-samples");
            if (Directory.Exists(samples)) ShowSamples("Voice samples it learned from", samples, null);
        }

        void ShowSamples(string title, string dir, string extra)
        {
            var card = Ui.Card();
            var st = new StackPanel();
            st.Children.Add(Ui.Text(title, 16, true));
            if (extra != null) st.Children.Add(Ui.Para(extra));
            var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            int i = 1;
            foreach (string f in Directory.GetFiles(dir, "sample_*.wav").OrderBy(x => x))
            {
                string file = f;
                var b = Ui.Button("▶  " + i++, false);
                b.Margin = new Thickness(0, 0, 8, 8);
                b.Click += (s, e) => Play(file);
                wrap.Children.Add(b);
            }
            st.Children.Add(wrap);
            card.Child = st;
            results.Children.Add(card);
        }

        void Play(string file)
        {
            try
            {
                if (player != null) player.Stop();
                player = new SoundPlayer(file);
                player.Play();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't play it: " + ex.Message, "Wake Word Maker");
            }
        }

        // ------------------------------------------------------------ voice page
        FrameworkElement BuildVoice()
        {
            var page = Ui.Page("Record my voice", "Your recordings make the wake word extra good at hearing you. They stay on this PC.");
            var card = Ui.Card();
            var st = new StackPanel();
            st.Children.Add(Ui.Label("Wake word to record"));
            st.Children.Add(recPhraseBox);
            st.Children.Add(Ui.Hint("Type it like on the Make page (one spelling is enough here)."));
            st.Children.Add(Ui.Para("How it works: press Start, wait for 'Say it now', say the wake word once, then wait for the next one. " +
                                    "Do " + RecGoal + " or more. Vary it: normal, fast, tired, louder, quieter, closer and farther away. Recording in the car (a laptop) is even better."));
            var prompt = new Border
            {
                Background = Ui.Brush("#F0EEFF"), CornerRadius = new CornerRadius(14), Padding = new Thickness(20),
                Margin = new Thickness(0, 16, 0, 12)
            };
            var ps = new StackPanel();
            recPrompt.HorizontalAlignment = HorizontalAlignment.Center;
            recPrompt.Text = "Ready";
            recCount.HorizontalAlignment = HorizontalAlignment.Center;
            ps.Children.Add(recPrompt);
            ps.Children.Add(recCount);
            prompt.Child = ps;
            st.Children.Add(prompt);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(recButton);
            var openFolder = Ui.Button("Open folder", false);
            openFolder.Margin = new Thickness(12, 0, 0, 0);
            openFolder.Click += (s, e) =>
            {
                string d = RecFolder();
                Directory.CreateDirectory(d);
                Process.Start("explorer.exe", "\"" + d + "\"");
            };
            buttons.Children.Add(openFolder);
            st.Children.Add(buttons);
            st.Children.Add(Ui.Hint("You can also put recordings from your phone in that folder (any audio files, one saying each)."));
            card.Child = st;
            page.Children.Add(card);

            var takesCard = Ui.Card();
            var ts = new StackPanel();
            ts.Children.Add(Ui.Text("Recordings", 16, true));
            ts.Children.Add(Ui.Hint("Click one to hear it, right-click to delete it."));
            takes.Margin = new Thickness(0, 10, 0, 0);
            ts.Children.Add(takes);
            takesCard.Child = ts;
            page.Children.Add(takesCard);

            recPhraseBox.TextChanged += (s, e) => LoadTakes();
            recButton.Click += (s, e) => ToggleRecording();
            return Ui.Wrap(page);
        }

        string RecFolder()
        {
            var sp = Phrase.Split(recPhraseBox.Text);
            string existing = Phrase.VoiceFolder(sp);
            return existing ?? Path.Combine(Paths.Voice, Phrase.SafeFolder(sp.Count > 0 ? sp[0] : "wake word"));
        }

        void LoadTakes()
        {
            takes.Children.Clear();
            string d = RecFolder();
            int n = 0;
            {
                foreach (string f in Phrase.Audio(d))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    n++;
                    string file = f;
                    var b = Ui.Button(n.ToString(), false);
                    b.MinWidth = 46;
                    b.Margin = new Thickness(0, 0, 6, 6);
                    b.ToolTip = Path.GetFileName(f);
                    if (ext == ".wav") b.Click += (s, e) => Play(file);
                    else b.Click += (s, e) =>
                    {
                        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
                        catch (Exception ex) { MessageBox.Show(this, "Couldn't play it: " + ex.Message, "Wake Word Maker"); }
                    };
                    var menu = new ContextMenu();
                    var del = new MenuItem { Header = "Delete" };
                    del.Click += (s, e) => { File.Delete(file); LoadTakes(); };
                    menu.Items.Add(del);
                    b.ContextMenu = menu;
                    takes.Children.Add(b);
                }
            }
            recCount.Text = n + " of " + RecGoal + " recordings";
        }

        void ToggleRecording()
        {
            if (recPhase != 0) { StopRecording("Stopped"); return; }
            if (Phrase.Split(recPhraseBox.Text).Count == 0) { MessageBox.Show(this, "Type the wake word first.", "Wake Word Maker"); return; }
            Directory.CreateDirectory(RecFolder());
            recButton.Content = "Stop";
            recPhraseBox.IsEnabled = false;
            NextTake();
        }

        void NextTake()
        {
            recPhase = 1;
            recPrompt.Text = "Get ready…";
            recPrompt.Foreground = Ui.Brush("#5B5F73");
            recTimer.Interval = TimeSpan.FromMilliseconds(1200);
            recTimer.Start();
        }

        void RecTick(object sender, EventArgs e)
        {
            recTimer.Stop();
            try
            {
                if (recPhase == 1)
                {
                    Mic.Start();
                    recPhase = 2;
                    recPrompt.Text = "Say it now: " + Phrase.Split(recPhraseBox.Text)[0];
                    recPrompt.Foreground = Ui.Brush("#C62F4B");
                    recTimer.Interval = TimeSpan.FromMilliseconds(2800);
                    recTimer.Start();
                }
                else if (recPhase == 2)
                {
                    string d = RecFolder();
                    string file = Path.Combine(d, "take_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".wav");
                    Mic.Save(file);
                    LoadTakes();
                    NextTake();
                }
            }
            catch (Exception ex)
            {
                StopRecording("Stopped");
                MessageBox.Show(this, ex.Message, "Wake Word Maker");
            }
        }

        void StopRecording(string text)
        {
            recTimer.Stop();
            if (recPhase == 2) Mic.Cancel();  // a half-said take isn't kept
            recPhase = 0;
            recPrompt.Text = text;
            recPrompt.Foreground = Ui.Brush("#1D1F2B");
            recButton.Content = "Start recording";
            recPhraseBox.IsEnabled = true;
            LoadTakes();
        }

        // ------------------------------------------------------------ closing
        async void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (recPhase != 0) StopRecording("Stopped");
            if (!busy || stopJob == null) return;
            if (MessageBox.Show(this, "Something is still running. Stop it and close?", "Wake Word Maker",
                                MessageBoxButton.YesNo) != MessageBoxResult.Yes) { e.Cancel = true; return; }
            e.Cancel = true;
            var stop = stopJob;
            busy = false;
            await stop();
            Closing -= OnClosing;
            Close();
        }
    }

    // ---------------------------------------------------------------- small UI helpers
    static class Ui
    {
        public static SolidColorBrush Brush(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        public static TextBlock Text(string text, double size, bool bold = false)
        {
            return new TextBlock
            {
                Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Brush("#1D1F2B")
            };
        }

        public static TextBlock Para(string text)
        {
            var t = Text(text, 13);
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 6, 0, 0);
            t.Foreground = Brush("#3A3D4D");
            return t;
        }

        public static TextBlock Label(string text)
        {
            var t = Text(text, 13, true);
            t.Margin = new Thickness(0, 14, 0, 6);
            return t;
        }

        public static TextBlock Hint(string text)
        {
            var t = Text(text, 12);
            t.Foreground = Brush("#6B6F82");
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 5, 0, 0);
            return t;
        }

        public static TextBox Input(string text)
        {
            return new TextBox { Text = text, Style = (Style)Application.Current.Resources["Input"] };
        }

        public static Button Button(string text, bool primary)
        {
            return new Button { Content = text, Style = (Style)Application.Current.Resources[primary ? "Primary" : "Secondary"] };
        }

        public static Border Card()
        {
            return new Border
            {
                Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(24),
                Margin = new Thickness(0, 0, 0, 16), BorderBrush = Brush("#E2E4EE"), BorderThickness = new Thickness(1)
            };
        }

        public static StackPanel Page(string title, string subtitle)
        {
            var p = new StackPanel { Margin = new Thickness(32, 28, 32, 16), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            p.Children.Add(Text(title, 26, true));
            var s = Text(subtitle, 14);
            s.Foreground = Brush("#5B5F73");
            s.Margin = new Thickness(0, 4, 0, 20);
            s.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(s);
            return p;
        }

        public static FrameworkElement Wrap(StackPanel page)
        {
            return page;
        }

        public const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='BaseButton' TargetType='Button'>
    <Setter Property='FontSize' Value='14'/>
    <Setter Property='Padding' Value='18,9'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='20' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.88'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.75'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Primary' TargetType='Button' BasedOn='{StaticResource BaseButton}'>
    <Setter Property='Background' Value='#5B4BDB'/>
    <Setter Property='Foreground' Value='White'/>
    <Setter Property='BorderThickness' Value='0'/>
  </Style>
  <Style x:Key='Secondary' TargetType='Button' BasedOn='{StaticResource BaseButton}'>
    <Setter Property='Background' Value='White'/>
    <Setter Property='Foreground' Value='#3B2FB0'/>
    <Setter Property='BorderBrush' Value='#C9C3F2'/>
    <Setter Property='BorderThickness' Value='1'/>
  </Style>
  <Style x:Key='Input' TargetType='TextBox'>
    <Setter Property='FontSize' Value='15'/>
    <Setter Property='Padding' Value='10,7'/>
    <Setter Property='BorderBrush' Value='#C9CCD9'/>
    <Setter Property='MinWidth' Value='340'/>
  </Style>
  <Style x:Key='Nav' TargetType='ToggleButton'>
    <Setter Property='FontSize' Value='14'/>
    <Setter Property='Foreground' Value='#E7E4FF'/>
    <Setter Property='Margin' Value='0,2'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ToggleButton'>
          <Border x:Name='b' Background='Transparent' CornerRadius='10' Padding='12,10'>
            <ContentPresenter HorizontalAlignment='Left'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#5A4FD0'/></Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='b' Property='Background' Value='#FFFFFF'/>
              <Setter Property='Foreground' Value='#3B2FB0'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
    }
}
