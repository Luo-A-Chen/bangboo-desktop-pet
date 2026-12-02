using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace CodexDesktopPet
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool selfTest = Array.Exists(args, delegate(string value) { return value == "--self-test"; });
            bool created;
            string mutexName = selfTest ? "Local\\CodexDesktopPetSelfTest" + ProcessId() : "Local\\CodexDesktopPet";
            using (Mutex mutex = new Mutex(true, mutexName, out created))
            {
                if (!created) return 0;
                try
                {
                    PetApplication pet = new PetApplication(selfTest);
                    pet.Run();
                    return 0;
                }
                catch (Exception error)
                {
                    if (selfTest)
                    {
                        Console.Error.WriteLine(error.ToString());
                        return 1;
                    }
                    MessageBox.Show(error.Message, Labels.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
            }
        }

        private static string ProcessId()
        {
            return System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
        }
    }

    internal static class Labels
    {
        public const string AppName = "Codex Desktop Pet";
        public const string ErrorTitle = "\u7bee\u7403\u5c0f\u9e2d\u65e0\u6cd5\u542f\u52a8";
        public const string AutomaticWalking = "\u81ea\u52a8\u884c\u8d70";
        public const string AlwaysOnTop = "\u59cb\u7ec8\u7f6e\u9876";
        public const string ClickThrough = "\u9f20\u6807\u7a7f\u900f";
        public const string Wave = "\u6325\u624b";
        public const string Jump = "\u8df3\u8dc3";
        public const string Think = "\u601d\u8003";
        public const string Wait = "\u7b49\u5f85";
        public const string Oops = "\u6cae\u4e27";
        public const string Review = "\u68c0\u67e5";
        public const string Size = "\u5927\u5c0f";
        public const string ResetPosition = "\u91cd\u7f6e\u4f4d\u7f6e";
        public const string ShowHide = "\u663e\u793a / \u9690\u85cf";
        public const string Exit = "\u9000\u51fa";
        public const string Sleep = "\u7761\u89c9";
        public const string Happy = "\u5f00\u5fc3";

        public static string SizePercent(int percent)
        {
            return percent.ToString() + "%";
        }
    }

    internal sealed class Animation
    {
        public int Row;
        public int[] Frames;
        public int[] Durations;
    }

    internal sealed class PetApplication
    {
        private const int CellWidth = 192;
        private const int CellHeight = 208;

        private readonly bool selfTest;
        private readonly string baseDirectory;
        private readonly string statePath;
        private readonly string appName;
        private readonly Dictionary<string, Animation> animations = new Dictionary<string, Animation>();
        private readonly Dictionary<string, object> savedState;
        private readonly Random random = new Random();
        private readonly BitmapSource[,] frames = new BitmapSource[11, 8];
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly double walkSpeed;
        private readonly double walkRange;
        private readonly double idleMin;
        private readonly double idleMax;
        private readonly double walkMin;
        private readonly double walkMax;
        private readonly double lookRadius;
        private readonly double speed;
        private readonly double sleepAfter;
        private readonly bool cursorLook;

        private Application application;
        private Window window;
        private Image petImage;
        private Forms.NotifyIcon notifyIcon;
        private ContextMenu contextMenu;
        private Forms.ToolStripMenuItem trayWalkingItem;
        private Forms.ToolStripMenuItem trayTopmostItem;
        private Forms.ToolStripMenuItem trayClickThroughItem;
        private readonly List<Forms.ToolStripMenuItem> traySizeItems = new List<Forms.ToolStripMenuItem>();
        private DispatcherTimer selfTestTimer;
        private IntPtr windowHandle;
        private string currentAnimation = "idle";
        private int frameIndex;
        private int animationLoops = -1;
        private int walkDirection = -1;
        private double anchorX;
        private bool anchorSet;
        private bool walkingEnabled;
        private bool hasLookDirections;
        private bool hasExtraActions;
        private bool dragging;
        private bool topmost;
        private bool clickThrough;
        private double scale;
        private DateTime nextFrameAt;
        private DateTime modeDeadline;
        private DateTime lastTickAt;
        private DateTime lastInteractionAt = DateTime.UtcNow;
        private double jumpBaseTop;
        private Window stickerWindow;
        private Image stickerImage;
        private DispatcherTimer stickerTimer;
        private readonly Dictionary<string, List<BitmapSource>> stickerCache = new Dictionary<string, List<BitmapSource>>();
        private bool stickersAvailable;

        public PetApplication(bool selfTest)
        {
            this.selfTest = selfTest;
            baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            statePath = Path.Combine(baseDirectory, "pet.state.json");
            Dictionary<string, object> config = ReadConfig();
            savedState = ReadState();
            appName = ReadString(config, "name", Labels.AppName);
            scale = ReadNumber(config, "scale", 0.78);
            scale = ReadNumber(savedState, "scale", scale);
            scale = Clamp(scale, 0.1, 1.0);
            walkSpeed = ReadNumber(config, "walkSpeed", 72.0);
            walkRange = Clamp(ReadNumber(config, "walkRangePixels", 280.0), 100.0, 1000.0);
            idleMin = ReadNumber(config, "idleMinSeconds", 3.0);
            idleMax = ReadNumber(config, "idleMaxSeconds", 7.0);
            walkMin = ReadNumber(config, "walkMinSeconds", 4.0);
            walkMax = ReadNumber(config, "walkMaxSeconds", 9.0);
            lookRadius = ReadNumber(config, "cursorLookRadius", 460.0);
            speed = Clamp(ReadNumber(config, "speed", 1.0), 0.5, 2.0);
            sleepAfter = Clamp(ReadNumber(config, "sleepAfterSeconds", 45.0), 5.0, 600.0);
            cursorLook = ReadBool(config, "cursorLook", false);
            walkingEnabled = ReadBool(config, "startWalking", true);
            walkingEnabled = ReadBool(savedState, "walking", walkingEnabled);
            topmost = ReadBool(config, "alwaysOnTop", true);
            topmost = ReadBool(savedState, "topmost", topmost);
            clickThrough = ReadBool(savedState, "clickThrough", false);
            walkDirection = random.Next(2) == 0 ? -1 : 1;
            BuildAnimations();
            BuildWindow(LoadAtlas());
            BuildMenus();
            BuildTrayIcon();
            LoadStickers();
        }

        public void Run()
        {
            application = new Application();
            application.ShutdownMode = ShutdownMode.OnMainWindowClose;
            application.MainWindow = window;
            RestoreOrResetPosition();
            SetAnimation("idle", -1);
            timer.Interval = TimeSpan.FromMilliseconds(20);
            timer.Tick += OnTick;
            timer.Start();

            window.Show();
            ShowSticker("startup");
            if (selfTest)
            {
                window.Opacity = 0.0;
                selfTestTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                selfTestTimer.Tick += delegate
                {
                    selfTestTimer.Stop();
                    window.Close();
                };
                selfTestTimer.Start();
            }
            application.Run();
        }

        private void BuildAnimations()
        {
            animations["idle"] = new Animation { Row = 0, Frames = new[] { 0, 1, 2, 3, 4, 5 }, Durations = new[] { 320, 130, 280, 130, 220, 340 } };
            animations["right"] = new Animation { Row = 1, Frames = new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, Durations = new[] { 110, 110, 110, 110, 110, 110, 110, 180 } };
            animations["left"] = new Animation { Row = 2, Frames = new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, Durations = new[] { 110, 110, 110, 110, 110, 110, 110, 180 } };
            animations["wave"] = new Animation { Row = 3, Frames = new[] { 0, 1, 2, 3 }, Durations = new[] { 130, 130, 130, 260 } };
            animations["jump"] = new Animation { Row = 4, Frames = new[] { 0, 1, 2, 3, 4 }, Durations = new[] { 120, 140, 200, 140, 240 } };
            animations["failed"] = new Animation { Row = 5, Frames = new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, Durations = new[] { 150, 150, 150, 150, 150, 150, 150, 220 } };
            animations["waiting"] = new Animation { Row = 6, Frames = new[] { 0, 1, 2, 3, 4, 5 }, Durations = new[] { 160, 160, 160, 160, 160, 280 } };
            animations["thinking"] = new Animation { Row = 7, Frames = new[] { 0, 1, 2, 3, 4, 5 }, Durations = new[] { 130, 130, 130, 130, 130, 240 } };
            animations["review"] = new Animation { Row = 8, Frames = new[] { 0, 1, 2, 3, 4, 5 }, Durations = new[] { 160, 160, 160, 160, 160, 300 } };
            animations["sleep"] = new Animation { Row = 9, Frames = new[] { 0, 1, 2, 3, 4, 5 }, Durations = new[] { 500, 500, 600, 700, 900, 1200 } };
            animations["happy"] = new Animation { Row = 10, Frames = new[] { 0, 1, 2, 3, 4, 5 }, Durations = new[] { 160, 160, 200, 260, 200, 280 } };
        }

        private void BuildWindow(BitmapSource atlas)
        {
            hasExtraActions = HasVisiblePixels(atlas, new Int32Rect(0, 9 * CellHeight, 8 * CellWidth, 2 * CellHeight));
            hasLookDirections = cursorLook && !hasExtraActions && HasVisiblePixels(atlas, new Int32Rect(0, 9 * CellHeight, 8 * CellWidth, 2 * CellHeight));
            for (int row = 0; row < 11; row++)
            {
                for (int column = 0; column < 8; column++)
                {
                    CroppedBitmap crop = new CroppedBitmap(atlas, new Int32Rect(column * CellWidth, row * CellHeight, CellWidth, CellHeight));
                    crop.Freeze();
                    frames[row, column] = crop;
                }
            }

            // 向右跑的官方第 1 行不是可循环跑动：第 0/1/7 帧偏正面，循环时会回正、卡顿。
            // 向左跑第 2 行全程侧向步态更顺。运行时用第 2 行的水平镜像作为向右跑（不改图集文件）。
            for (int column = 0; column < 8; column++)
            {
                if (frames[2, column] != null)
                    frames[1, column] = FlipHorizontal(frames[2, column]);
            }

            window = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                SnapsToDevicePixels = true,
                Focusable = false,
                Topmost = topmost,
                Title = appName,
                Width = CellWidth * scale,
                Height = CellHeight * scale
            };
            petImage = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(petImage, BitmapScalingMode.NearestNeighbor);
            window.Content = petImage;

            window.SourceInitialized += delegate
            {
                windowHandle = new WindowInteropHelper(window).Handle;
                if (clickThrough) SetClickThrough(true);
            };
            window.MouseLeftButtonDown += OnMouseLeftButtonDown;
            window.MouseRightButtonUp += delegate { contextMenu.IsOpen = true; };
            window.Closed += OnClosed;
        }

        private static bool HasVisiblePixels(BitmapSource source, Int32Rect area)
        {
            FormatConvertedBitmap converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0.0);
            int stride = area.Width * 4;
            byte[] pixels = new byte[stride * area.Height];
            converted.CopyPixels(area, pixels, stride, 0);
            for (int index = 3; index < pixels.Length; index += 4)
            {
                if (pixels[index] != 0) return true;
            }
            return false;
        }

        private void BuildMenus()
        {
            contextMenu = new ContextMenu();
            MenuItem wave = Item(Labels.Wave);
            MenuItem jump = Item(Labels.Jump);
            MenuItem think = Item(Labels.Think);
            MenuItem wait = Item(Labels.Wait);
            MenuItem oops = Item(Labels.Oops);
            MenuItem review = Item(Labels.Review);
            MenuItem sleep = Item(Labels.Sleep);
            MenuItem happy = Item(Labels.Happy);
            contextMenu.Items.Add(wave);
            contextMenu.Items.Add(jump);
            contextMenu.Items.Add(think);
            contextMenu.Items.Add(wait);
            contextMenu.Items.Add(oops);
            contextMenu.Items.Add(review);
            if (hasExtraActions)
            {
                contextMenu.Items.Add(sleep);
                contextMenu.Items.Add(happy);
            }
            window.ContextMenu = contextMenu;

            wave.Click += delegate { StartAction("wave", 2); };
            sleep.Click += delegate { StartAction("sleep", -1); };
            happy.Click += delegate { StartAction("happy", 2); };
            jump.Click += delegate { StartAction("jump", 1); };
            think.Click += delegate { StartAction("thinking", 3); };
            wait.Click += delegate { StartAction("waiting", 2); };
            oops.Click += delegate { StartAction("failed", 1); };
            review.Click += delegate { StartAction("review", 2); };
        }

        private void BuildTrayIcon()
        {
            notifyIcon = new Forms.NotifyIcon
            {
                Text = appName.Length > 63 ? appName.Substring(0, 63) : appName,
                Icon = CreateTrayIcon(frames[0, 0]),
                Visible = true
            };
            Forms.ContextMenuStrip tray = new Forms.ContextMenuStrip();
            Forms.ToolStripMenuItem show = new Forms.ToolStripMenuItem(Labels.ShowHide);
            trayWalkingItem = new Forms.ToolStripMenuItem(Labels.AutomaticWalking) { CheckOnClick = true, Checked = walkingEnabled };
            trayTopmostItem = new Forms.ToolStripMenuItem(Labels.AlwaysOnTop) { CheckOnClick = true, Checked = window.Topmost };
            trayClickThroughItem = new Forms.ToolStripMenuItem(Labels.ClickThrough) { CheckOnClick = true, Checked = clickThrough };
            Forms.ToolStripMenuItem size = new Forms.ToolStripMenuItem(Labels.Size);
            for (int percent = 10; percent <= 100; percent += 10)
            {
                int selectedPercent = percent;
                Forms.ToolStripMenuItem sizeItem = new Forms.ToolStripMenuItem(Labels.SizePercent(selectedPercent)) { CheckOnClick = true };
                sizeItem.Click += delegate { SetScale(selectedPercent / 100.0); };
                size.DropDownItems.Add(sizeItem);
                traySizeItems.Add(sizeItem);
            }
            Forms.ToolStripMenuItem reset = new Forms.ToolStripMenuItem(Labels.ResetPosition);
            Forms.ToolStripMenuItem exit = new Forms.ToolStripMenuItem(Labels.Exit);
            tray.Items.Add(show);
            tray.Items.Add(new Forms.ToolStripSeparator());
            tray.Items.Add(trayWalkingItem);
            tray.Items.Add(trayTopmostItem);
            tray.Items.Add(trayClickThroughItem);
            tray.Items.Add(new Forms.ToolStripSeparator());
            tray.Items.Add(size);
            tray.Items.Add(reset);
            tray.Items.Add(new Forms.ToolStripSeparator());
            tray.Items.Add(exit);
            notifyIcon.ContextMenuStrip = tray;
            UpdateTraySizeChecks();
            show.Click += delegate { ToggleVisibility(); };
            notifyIcon.DoubleClick += delegate { ToggleVisibility(); };
            trayWalkingItem.Click += delegate { walkingEnabled = trayWalkingItem.Checked; if (!walkingEnabled) StartIdle(); SaveState(); };
            trayTopmostItem.Click += delegate { topmost = trayTopmostItem.Checked; window.Topmost = topmost; SaveState(); };
            trayClickThroughItem.Click += delegate { SetClickThrough(trayClickThroughItem.Checked); SaveState(); };
            reset.Click += delegate { ResetPosition(); SaveState(); };
            exit.Click += delegate { window.Close(); };
        }

        private static MenuItem Item(string text)
        {
            return new MenuItem { Header = text };
        }

        private static MenuItem CheckItem(string text, bool value)
        {
            return new MenuItem { Header = text, IsCheckable = true, IsChecked = value };
        }

        private void UpdateTraySizeChecks()
        {
            foreach (Forms.ToolStripMenuItem item in traySizeItems)
            {
                string text = item.Text.TrimEnd('%');
                int percent;
                item.Checked = int.TryParse(text, out percent) && Math.Abs(scale - (percent / 100.0)) < 0.001;
            }
        }

        private BitmapSource LoadAtlas()
        {
            string[] candidates =
            {
                Path.Combine(baseDirectory, "spritesheet.png"),
                Path.Combine(baseDirectory, "assets", "spritesheet.png")
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    try { return LoadBitmap(File.OpenRead(path)); }
                    catch { }
                }
            }
            Stream embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexDesktopPet.Atlas.png");
            if (embedded == null) throw new FileNotFoundException("The embedded sprite atlas is missing.");
            return LoadBitmap(embedded);
        }

        private static BitmapSource LoadBitmap(Stream stream)
        {
            using (stream)
            {
                BitmapImage bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                if (bitmap.PixelWidth != 1536 || bitmap.PixelHeight != 2288) throw new InvalidDataException("Sprite atlas must be 1536x2288.");
                return bitmap;
            }
        }

        private Drawing.Icon CreateTrayIcon(BitmapSource source)
        {
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (MemoryStream stream = new MemoryStream())
            {
                encoder.Save(stream);
                stream.Position = 0;
                using (Drawing.Bitmap original = new Drawing.Bitmap(stream))
                using (Drawing.Bitmap small = new Drawing.Bitmap(64, 64))
                using (Drawing.Graphics graphics = Drawing.Graphics.FromImage(small))
                {
                    graphics.Clear(Drawing.Color.Transparent);
                    graphics.DrawImage(original, new Drawing.Rectangle(0, 0, 64, 64), 0, 0, original.Width, original.Height, Drawing.GraphicsUnit.Pixel);
                    IntPtr handle = small.GetHicon();
                    Drawing.Icon icon = (Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone();
                    NativeMethods.DestroyIcon(handle);
                    return icon;
                }
            }
        }

        private void SetAnimation(string name, int loops)
        {
            currentAnimation = name;
            frameIndex = 0;
            animationLoops = loops;
            Animation animation = animations[name];
            SetFrame(animation.Row, animation.Frames[0]);
            nextFrameAt = DateTime.UtcNow.AddMilliseconds(animation.Durations[0] / speed);
            if (name == "jump") jumpBaseTop = window.Top;
        }

        private void SetFrame(int row, int column)
        {
            petImage.Source = frames[row, column];
        }

        private double PetCenterX
        {
            get { return window.Left + window.Width / 2.0; }
        }

        private void StartIdle()
        {
            SetAnimation("idle", -1);
            modeDeadline = DateTime.UtcNow.AddSeconds(RandomDuration(idleMin, idleMax));
            // 小概率把领地锚点挪到当前位置，让活动区域随时间缓慢漂移
            if (anchorSet && random.NextDouble() < 0.2) anchorX = PetCenterX;
        }

        private void StartWalk()
        {
            if (!walkingEnabled) { StartIdle(); return; }
            if (!anchorSet) { anchorX = PetCenterX; anchorSet = true; }
            SetAnimation(walkDirection > 0 ? "right" : "left", -1);
            modeDeadline = DateTime.UtcNow.AddSeconds(RandomDuration(walkMin, walkMax));
        }

        private void StartAction(string name, int loops)
        {
            lastInteractionAt = DateTime.UtcNow;
            SetAnimation(name, loops);
            modeDeadline = DateTime.MaxValue;
        }

        private double RandomDuration(double minimum, double maximum)
        {
            return minimum + random.NextDouble() * Math.Max(0.1, maximum - minimum);
        }

        private void OnTick(object sender, EventArgs args)
        {
            DateTime now = DateTime.UtcNow;
            double elapsed = Math.Min(0.1, (now - lastTickAt).TotalSeconds);
            lastTickAt = now;
            if (now >= nextFrameAt)
            {
                Animation animation = animations[currentAnimation];
                frameIndex++;
                if (frameIndex >= animation.Frames.Length)
                {
                    if (animationLoops == -1) frameIndex = 0;
                    else if (animationLoops > 1) { animationLoops--; frameIndex = 0; }
                    else { if (currentAnimation == "jump") window.Top = jumpBaseTop; StartIdle(); animation = animations[currentAnimation]; }
                }
                if (currentAnimation == "jump")
                {
                    int[] offsets = { 0, -18, -42, -18, 0 };
                    window.Top = jumpBaseTop + offsets[frameIndex] * scale;
                }
                animation = animations[currentAnimation];
                SetFrame(animation.Row, animation.Frames[frameIndex]);
                nextFrameAt = now.AddMilliseconds(animation.Durations[frameIndex] / speed);
            }

            if ((currentAnimation == "right" || currentAnimation == "left") && !dragging)
            {
                Rect work = GetCurrentWorkArea();
                // 领地约束：只在锚点 ±walkRange/2 的区域内往返
                double center = PetCenterX;
                if (walkDirection > 0 && center >= anchorX + walkRange / 2.0) { walkDirection = -1; SetAnimation("left", -1); }
                else if (walkDirection < 0 && center <= anchorX - walkRange / 2.0) { walkDirection = 1; SetAnimation("right", -1); }
                window.Left += walkDirection * walkSpeed * elapsed;
                if (window.Left <= work.Left) { window.Left = work.Left; walkDirection = 1; SetAnimation("right", -1); }
                else if (window.Left + window.Width >= work.Right) { window.Left = work.Right - window.Width; walkDirection = -1; SetAnimation("left", -1); }
            }

            if (now >= modeDeadline)
            {
                if (currentAnimation == "idle" && walkingEnabled) StartWalk();
                else if (currentAnimation == "left" || currentAnimation == "right")
                {
                    if (hasExtraActions && random.NextDouble() < 0.12) StartAction("happy", 2);
                    else StartIdle();
                }
            }

            if (hasExtraActions && currentAnimation == "idle" && !contextMenu.IsOpen &&
                (now - lastInteractionAt).TotalSeconds > sleepAfter)
            {
                SetAnimation("sleep", -1);
                modeDeadline = DateTime.MaxValue;
            }

            if (hasLookDirections && currentAnimation == "idle" && !contextMenu.IsOpen)
            {
                System.Drawing.Point mouse = Forms.Control.MousePosition;
                Point local = window.PointFromScreen(new Point(mouse.X, mouse.Y));
                double dx = local.X - window.Width / 2.0;
                double dy = local.Y - window.Height / 2.0;
                if (Math.Sqrt(dx * dx + dy * dy) <= lookRadius)
                {
                    double angle = Math.Atan2(dx, -dy) * 180.0 / Math.PI;
                    if (angle < 0) angle += 360.0;
                    int index = ((int)Math.Round(angle / 22.5)) % 16;
                    SetFrame(index < 8 ? 9 : 10, index % 8);
                }
            }
        }

        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
        {
            if (currentAnimation == "sleep") StartIdle();
            if (args.ClickCount >= 2) { StartAction("jump", 1); ShowSticker("doubleClick"); return; }
            lastInteractionAt = DateTime.UtcNow;
            Point press = args.GetPosition(window);
            dragging = true;
            window.DragMove();
            dragging = false;
            Point release = Mouse.GetPosition(window);
            bool moved = Math.Abs(release.X - press.X) > 3.0 || Math.Abs(release.Y - press.Y) > 3.0;
            if (moved) { anchorX = PetCenterX; anchorSet = true; }
            EnsureWindowVisible();
            SaveState();
            modeDeadline = DateTime.UtcNow.AddSeconds(4);
            if (!moved) ShowSticker("click");
        }

        private void OnClosed(object sender, EventArgs args)
        {
            timer.Stop();
            if (selfTestTimer != null) selfTestTimer.Stop();
            HideSticker();
            SaveState();
            if (notifyIcon != null) { notifyIcon.Visible = false; notifyIcon.Dispose(); }
        }

        private void ToggleVisibility()
        {
            if (window.IsVisible) { HideSticker(); window.Hide(); } else { window.Show(); }
        }

        private void RestoreOrResetPosition()
        {
            double left;
            double top;
            if (TryReadNumber(savedState, "left", out left) &&
                TryReadNumber(savedState, "top", out top) &&
                IsWindowVisible(left, top))
            {
                window.Left = left;
                window.Top = top;
            }
            else
            {
                ResetPosition();
            }
        }

        private void ResetPosition()
        {
            Forms.Screen screen = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
            Rect work = ScreenToRect(screen.WorkingArea);
            window.Left = work.Right - window.Width - 20;
            window.Top = work.Bottom - window.Height - 8;
        }

        private Rect GetCurrentWorkArea()
        {
            Drawing.Point center = new Drawing.Point(
                (int)Math.Round(window.Left + window.Width / 2.0),
                (int)Math.Round(window.Top + window.Height / 2.0));
            Forms.Screen screen = Forms.Screen.FromPoint(center);
            return ScreenToRect(screen.WorkingArea);
        }

        private static Rect ScreenToRect(Drawing.Rectangle area)
        {
            return new Rect(area.Left, area.Top, area.Width, area.Height);
        }

        private bool IsWindowVisible(double left, double top)
        {
            Rect bounds = new Rect(left, top, window.Width, window.Height);
            double minimumX = Math.Min(24.0, bounds.Width);
            double minimumY = Math.Min(24.0, bounds.Height);
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                Rect area = ScreenToRect(screen.WorkingArea);
                double overlapX = Math.Min(bounds.Right, area.Right) - Math.Max(bounds.Left, area.Left);
                double overlapY = Math.Min(bounds.Bottom, area.Bottom) - Math.Max(bounds.Top, area.Top);
                if (overlapX >= minimumX && overlapY >= minimumY) return true;
            }
            return false;
        }

        private void EnsureWindowVisible()
        {
            Rect work = GetCurrentWorkArea();
            if (window.Left < work.Left) window.Left = work.Left;
            if (window.Top < work.Top) window.Top = work.Top;
            if (window.Left + window.Width > work.Right) window.Left = work.Right - window.Width;
            if (window.Top + window.Height > work.Bottom) window.Top = work.Bottom - window.Height;
        }

        private void SetScale(double newScale)
        {
            double center = window.Left + window.Width / 2.0;
            double bottom = window.Top + window.Height;
            scale = Clamp(newScale, 0.1, 1.0);
            window.Width = CellWidth * scale;
            window.Height = CellHeight * scale;
            window.Left = center - window.Width / 2.0;
            window.Top = bottom - window.Height;
            EnsureWindowVisible();
            UpdateTraySizeChecks();
            SaveState();
        }

        private void SetClickThrough(bool enabled)
        {
            clickThrough = enabled;
            if (windowHandle == IntPtr.Zero) return;
            long style = NativeMethods.GetWindowLongPtr(windowHandle, NativeMethods.GWL_EXSTYLE).ToInt64();
            if (enabled) style |= NativeMethods.WS_EX_TRANSPARENT;
            else style &= ~NativeMethods.WS_EX_TRANSPARENT;
            NativeMethods.SetWindowLongPtr(windowHandle, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
        }

        private void LoadStickers()
        {
            try
            {
                string directory = Path.Combine(baseDirectory, "assets", "stickers");
                string manifestPath = Path.Combine(directory, "stickers.json");
                if (!File.Exists(manifestPath)) { DebugLog("stickers manifest not found: " + manifestPath); return; }
                Dictionary<string, object> manifest = TryReadJson(manifestPath);
                if (manifest == null) { DebugLog("stickers manifest parse failed: " + manifestPath); return; }
                foreach (KeyValuePair<string, object> pair in manifest)
                {
                    // JavaScriptSerializer 把 JSON 数组反序列化为 ArrayList，需按非泛型 IList 接收。
                    System.Collections.IList names = pair.Value as System.Collections.IList;
                    if (names == null) continue;
                    List<BitmapSource> images = new List<BitmapSource>();
                    foreach (object entry in names)
                    {
                        string name = entry as string;
                        if (name == null) continue;
                        string path = Path.Combine(directory, name);
                        if (!File.Exists(path)) continue;
                        try
                        {
                            BitmapImage bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.UriSource = new Uri(path);
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.EndInit();
                            bitmap.Freeze();
                            images.Add(bitmap);
                        }
                        catch
                        {
                        }
                    }
                    if (images.Count > 0) stickerCache[pair.Key] = images;
                }
                stickersAvailable = stickerCache.Count > 0;
            }
            catch (Exception error)
            {
                stickerCache.Clear();
                stickersAvailable = false;
                DebugLog("LoadStickers FAIL: " + error);
            }
        }

        private static void DebugLog(string message)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pet.debug.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\r\n");
            }
            catch
            {
            }
        }

        private void BuildStickerWindow()
        {
            stickerWindow = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                Focusable = false,
                SnapsToDevicePixels = true,
                Title = appName
            };
            stickerImage = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
            stickerWindow.Content = stickerImage;
            stickerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            stickerTimer.Tick += delegate { HideSticker(); };
            stickerWindow.MouseLeftButtonDown += delegate { HideSticker(); };
        }

        private void ShowSticker(string eventName)
        {
            if (selfTest || !stickersAvailable || !window.IsVisible) return;
            List<BitmapSource> images;
            if (!stickerCache.TryGetValue(eventName, out images) || images.Count == 0) return;
            BitmapSource sticker = images[random.Next(images.Count)];
            double size = Math.Max(60.0, window.Width * 0.9);
            Rect work = GetCurrentWorkArea();
            double left = window.Left + window.Width / 2.0 - size / 2.0;
            double top = window.Top - size - 6.0;
            if (top < work.Top) top = window.Top + window.Height + 6.0;
            if (left < work.Left) left = work.Left;
            if (left + size > work.Right) left = work.Right - size;
            if (stickerWindow == null) BuildStickerWindow();
            stickerWindow.Width = size;
            stickerWindow.Height = size;
            stickerWindow.Left = left;
            stickerWindow.Top = top;
            stickerWindow.Topmost = topmost;
            stickerImage.Source = sticker;
            stickerWindow.Show();
            stickerTimer.Stop();
            stickerTimer.Start();
        }

        private void HideSticker()
        {
            if (stickerTimer != null) stickerTimer.Stop();
            if (stickerWindow != null && stickerWindow.IsVisible) stickerWindow.Hide();
        }

        private static Dictionary<string, object> ReadConfig()
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDirectory, "pet.config.json"),
                Path.Combine(baseDirectory, "dist", "pet.config.json")
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    Dictionary<string, object> config = TryReadJson(path);
                    if (config != null) return config;
                }
            }

            Stream embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexDesktopPet.Config.json");
            if (embedded != null)
            {
                try
                {
                    using (embedded)
                    using (StreamReader reader = new StreamReader(embedded))
                    {
                        return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    }
                }
                catch
                {
                }
            }
            return new Dictionary<string, object>();
        }

        private Dictionary<string, object> ReadState()
        {
            if (File.Exists(statePath))
            {
                Dictionary<string, object> state = TryReadJson(statePath);
                if (state != null) return state;
            }
            return new Dictionary<string, object>();
        }

        private static Dictionary<string, object> TryReadJson(string path)
        {
            try
            {
                return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch (Exception error)
            {
                DebugLog("json parse error " + Path.GetFileName(path) + ": " + error.GetType().Name + " " + error.Message);
                return null;
            }
        }

        private void SaveState()
        {
            try
            {
                Dictionary<string, object> state = new Dictionary<string, object>();
                state["left"] = window.Left;
                state["top"] = window.Top;
                state["scale"] = scale;
                state["topmost"] = topmost;
                state["walking"] = walkingEnabled;
                state["clickThrough"] = clickThrough;
                File.WriteAllText(statePath, new JavaScriptSerializer().Serialize(state));
            }
            catch
            {
            }
        }

        private static bool TryReadNumber(Dictionary<string, object> config, string key, out double result)
        {
            object value;
            result = 0.0;
            if (config.TryGetValue(key, out value))
            {
                try
                {
                    result = Convert.ToDouble(value);
                    return !double.IsNaN(result) && !double.IsInfinity(result);
                }
                catch
                {
                }
            }
            return false;
        }

        private static double Clamp(double value, double minimum, double maximum)
        {
            if (value < minimum) return minimum;
            if (value > maximum) return maximum;
            return value;
        }

        private static BitmapSource FlipHorizontal(BitmapSource source)
        {
            FormatConvertedBitmap converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0.0);
            int width = converted.PixelWidth;
            int height = converted.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);
            byte[] flipped = new byte[pixels.Length];
            for (int y = 0; y < height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int src = row + x * 4;
                    int dst = row + (width - 1 - x) * 4;
                    flipped[dst] = pixels[src];
                    flipped[dst + 1] = pixels[src + 1];
                    flipped[dst + 2] = pixels[src + 2];
                    flipped[dst + 3] = pixels[src + 3];
                }
            }
            BitmapSource result = BitmapSource.Create(width, height, converted.DpiX, converted.DpiY, PixelFormats.Bgra32, null, flipped, stride);
            result.Freeze();
            return result;
        }

        private static double ReadNumber(Dictionary<string, object> config, string key, double fallback)
        {
            object value;
            if (config.TryGetValue(key, out value)) { try { return Convert.ToDouble(value); } catch { } }
            return fallback;
        }

        private static bool ReadBool(Dictionary<string, object> config, string key, bool fallback)
        {
            object value;
            if (config.TryGetValue(key, out value)) { try { return Convert.ToBoolean(value); } catch { } }
            return fallback;
        }

        private static string ReadString(Dictionary<string, object> config, string key, string fallback)
        {
            object value;
            if (config.TryGetValue(key, out value) && value != null)
            {
                string text = Convert.ToString(value).Trim();
                if (text.Length > 0) return text;
            }
            return fallback;
        }
    }

    internal static class NativeMethods
    {
        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_TRANSPARENT = 0x00000020;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        public static extern IntPtr GetWindowLongPtr(IntPtr handle, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        public static extern IntPtr SetWindowLongPtr(IntPtr handle, int index, IntPtr value);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);
    }
}
