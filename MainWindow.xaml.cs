using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ArchiveEasy
{
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
        private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly Stopwatch _watch = new();
        private string _folder = "";
        private string _lastArchive = "";
        private string _busyStatus = "";
        private bool _busy;

        public MainWindow()
        {
            InitializeComponent();
            RarRadio.Checked += Options_Changed;
            ZipRadio.Checked += Options_Changed;
            FastRadio.Checked += Options_Changed;
            NormalRadio.Checked += Options_Changed;
            MaximumRadio.Checked += Options_Changed;
            ExtremeRadio.Checked += Options_Changed;
            _ticker.Tick += (_, _) =>
            {
                if (_busy) StatusText.Text = _busyStatus + "  ·  " + FormatDuration(_watch.Elapsed);
            };
            UpdateOptionsHint();
            ApplyCommandLine();
        }

        private bool UseRar => RarRadio.IsChecked == true;

        private string CurrentPreset
        {
            get
            {
                if (FastRadio.IsChecked == true) return "fast";
                if (MaximumRadio.IsChecked == true) return "max";
                if (ExtremeRadio.IsChecked == true) return "extreme";
                return "normal";
            }
        }

        private void Options_Changed(object sender, RoutedEventArgs e)
        {
            if (PresetHint == null) return;
            UpdateOptionsHint();
        }

        private void UpdateOptionsHint()
        {
            bool rar = UseRar;
            string p = CurrentPreset;
            string text;
            if (p == "fast")
                text = rar ? "-m1 — быстро, но слабее сжатие."
                           : "Fastest — быстро, но слабее сжатие.";
            else if (p == "max")
                text = rar ? "-m5 -s — медленнее обычного, меньше архив (solid)."
                           : "SmallestSize — медленнее, но архив меньше.";
            else if (p == "extreme")
                text = rar ? "-m5 -s -md512m — самый долгий режим, может занять много RAM."
                           : "SmallestSize — это максимум для ZIP; «Экстремально» влияет только на RAR.";
            else
                text = rar ? "-m3 — обычный баланс времени и размера."
                           : "Optimal — обычный баланс времени и размера.";
            PresetHint.Text = "Сейчас: " + (rar ? "RAR" : "ZIP") + " · " + text;
        }

        /// <summary>Скрытые ключи для автопроверки: --folder X --format rar|zip --preset fast|normal|max|extreme --auto.</summary>
        private void ApplyCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            string folder = null, format = null, preset = null;
            bool auto = false;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--folder" && i + 1 < args.Length) folder = args[++i];
                else if (args[i] == "--format" && i + 1 < args.Length) format = args[++i].ToLowerInvariant();
                else if (args[i] == "--preset" && i + 1 < args.Length) preset = args[++i].ToLowerInvariant();
                else if (args[i] == "--auto") auto = true;
            }
            if (format == "zip") ZipRadio.IsChecked = true;
            else if (format == "rar") RarRadio.IsChecked = true;
            if (preset == "fast") FastRadio.IsChecked = true;
            else if (preset == "normal") NormalRadio.IsChecked = true;
            else if (preset == "max") MaximumRadio.IsChecked = true;
            else if (preset == "extreme") ExtremeRadio.IsChecked = true;
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) SelectFolder(folder);
            if (auto) Loaded += (_, _) => CompressButton_Click(this, new RoutedEventArgs());
        }

        private void ChooseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
                var dlg = new OpenFolderDialog { Title = "Выбери папку для сжатия" };
                if (dlg.ShowDialog(this) == true) SelectFolder(dlg.FolderName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть выбор папки:\n" + ex.Message,
                                "Архиватор", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            if (!_busy && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null)
                {
                    foreach (string p in paths)
                    {
                        if (Directory.Exists(p)) { e.Effects = DragDropEffects.Copy; break; }
                    }
                }
            }
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (_busy) return;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null) return;
            foreach (string p in paths)
            {
                if (Directory.Exists(p)) { SelectFolder(p); return; }
            }
            MessageBox.Show(this, "Нужно перетащить именно папку, а не файл.",
                            "Архиватор", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void SelectFolder(string path)
        {
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Неверный путь:\n" + ex.Message,
                                "Архиватор", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!Directory.Exists(full))
            {
                MessageBox.Show(this, "Папка не найдена:\n" + full,
                                "Архиватор", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar))))
            {
                MessageBox.Show(this, "Нельзя сжать корень диска — выбери папку внутри него.",
                                "Архиватор", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _folder = full.TrimEnd(Path.DirectorySeparatorChar);
            _lastArchive = "";
            FolderPathText.Text = _folder;
            FolderPathText.ToolTip = _folder;
            FolderHintText.Text = "Папка выбрана · архив будет создан рядом с ней";
            ResultPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = "Готово к сжатию. Нажми «Сжать».";
            CompressButton.IsEnabled = !_busy;
        }

        private async void CompressButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || string.IsNullOrEmpty(_folder) || !Directory.Exists(_folder)) return;
            string folder = _folder;
            string parent = Path.GetDirectoryName(folder);
            string stem = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(stem)) return;

            bool rar = UseRar;
            string preset = CurrentPreset;
            string ext = rar ? ".rar" : ".zip";
            string archive = UniqueArchivePath(parent, stem, ext);
            string rarExe = null;
            if (rar)
            {
                rarExe = FindRar();
                if (rarExe == null)
                {
                    MessageBox.Show(this, "RAR-архив нельзя создать: не найден WinRAR.\nОжидается C:\\Program Files\\WinRAR\\rar.exe.",
                                    "Архиватор", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            _lastArchive = "";
            ResultPanel.Visibility = Visibility.Collapsed;
            WorkProgress.Visibility = Visibility.Visible;
            _busy = true;
            _busyStatus = "Сжимаю «" + stem + "» → " + Path.GetFileName(archive);
            StatusText.Text = _busyStatus;
            ChooseButton.IsEnabled = false;
            FormatPanel.IsEnabled = false;
            PresetPanel.IsEnabled = false;
            CompressButton.IsEnabled = false;
            CompressButton.Content = "СЖИМАЮ…";
            AllowDrop = false;
            _watch.Restart();
            _ticker.Start();

            long sourceBytes = 0;
            try
            {
                sourceBytes = await Task.Run(() => MeasureFolder(folder));
                if (rar)
                {
                    var res = await Task.Run(() => RunRar(folder, archive, preset, rarExe));
                    if (res.code > 1)
                        throw new InvalidOperationException("WinRAR вернул код " + res.code + ". " + res.tail);
                    if (!File.Exists(archive))
                        throw new InvalidOperationException("WinRAR завершился, но архив не найден.");
                }
                else
                {
                    await Task.Run(() => RunZip(folder, archive, preset));
                }
                if (!File.Exists(archive) || new FileInfo(archive).Length == 0)
                    throw new InvalidOperationException("Архив не создан или пуст.");

                _watch.Stop();
                _ticker.Stop();
                ShowResult(archive, sourceBytes, new FileInfo(archive).Length);
            }
            catch (Exception ex)
            {
                _watch.Stop();
                _ticker.Stop();
                try { if (File.Exists(archive)) File.Delete(archive); } catch { }
                ResultPanel.Visibility = Visibility.Collapsed;
                StatusText.Text = "Ошибка: " + ex.Message;
                MessageBox.Show(this, "Сжать не получилось:\n" + ex.Message,
                                "Архиватор", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _busy = false;
                _watch.Stop();
                _ticker.Stop();
                WorkProgress.Visibility = Visibility.Collapsed;
                ChooseButton.IsEnabled = true;
                FormatPanel.IsEnabled = true;
                PresetPanel.IsEnabled = true;
                CompressButton.IsEnabled = !string.IsNullOrEmpty(_folder);
                CompressButton.Content = "СЖАТЬ";
                AllowDrop = true;
            }
        }

        private void ShowResult(string archive, long sourceBytes, long archiveBytes)
        {
            _lastArchive = archive;
            ResultTitle.Text = Path.GetFileName(archive);
            string line = "Было: " + FormatBytes(sourceBytes) + "   →   Стало: " + FormatBytes(archiveBytes);
            if (sourceBytes > 0)
            {
                double saved = (1.0 - (double)archiveBytes / sourceBytes) * 100.0;
                if (saved < 0) saved = 0;
                line += "   ·   сжато на " + saved.ToString("0.#", Ru) + "%";
            }
            ResultStatsText.Text = line;
            ResultPathText.Text = archive;
            ResultPanel.Visibility = Visibility.Visible;
            StatusText.Text = "Готово за " + FormatDuration(_watch.Elapsed) + ".";
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            if (_lastArchive.Length == 0) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + _lastArchive + "\"")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Архиватор", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static string UniqueArchivePath(string dir, string stem, string ext)
        {
            string path = Path.Combine(dir, stem + ext);
            int i = 2;
            while (File.Exists(path) || Directory.Exists(path))
            {
                path = Path.Combine(dir, stem + "_" + i + ext);
                i++;
            }
            return path;
        }

        private static long MeasureFolder(string folder)
        {
            long total = 0;
            foreach (string f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
            }
            return total;
        }

        private static string FindRar()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            foreach (string p in new[]
                     {
                         Path.Combine(pf, "WinRAR", "rar.exe"),
                         Path.Combine(pf86, "WinRAR", "rar.exe")
                     })
            {
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static (int code, string tail) RunRar(string folder, string archive, string preset, string rarExe)
        {
            string parent = Path.GetDirectoryName(folder);
            string name = Path.GetFileName(folder);
            var psi = new ProcessStartInfo
            {
                FileName = rarExe,
                WorkingDirectory = parent,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("a");
            psi.ArgumentList.Add("-r");
            psi.ArgumentList.Add("-y");
            if (preset == "fast") psi.ArgumentList.Add("-m1");
            else if (preset == "max")
            {
                psi.ArgumentList.Add("-m5");
                psi.ArgumentList.Add("-s");
            }
            else if (preset == "extreme")
            {
                psi.ArgumentList.Add("-m5");
                psi.ArgumentList.Add("-s");
                psi.ArgumentList.Add("-md512m");
            }
            else psi.ArgumentList.Add("-m3");
            psi.ArgumentList.Add(archive);
            psi.ArgumentList.Add(name);

            using var p = Process.Start(psi);
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            p.WaitForExit();
            string all = outTask.Result + "\n" + errTask.Result;
            string tail = all.Trim();
            if (tail.Length > 900) tail = tail.Substring(tail.Length - 900);
            return (p.ExitCode, tail);
        }

        private static void RunZip(string folder, string archive, string preset)
        {
            CompressionLevel level = CompressionLevel.Optimal;
            if (preset == "fast") level = CompressionLevel.Fastest;
            else if (preset == "max" || preset == "extreme") level = CompressionLevel.SmallestSize;
            ZipFile.CreateFromDirectory(folder, archive, level, true);
        }

        private static string FormatDuration(TimeSpan ts)
        {
            if (ts.TotalHours >= 1) return string.Format("{0}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            return string.Format("{0}:{1:00}", (int)ts.TotalMinutes, ts.Seconds);
        }

        private static string FormatBytes(long value)
        {
            if (value < 0) value = 0;
            if (value >= 1024L * 1024 * 1024) return (value / 1024.0 / 1024.0 / 1024.0).ToString("0.##", Ru) + " ГБ";
            if (value >= 1024L * 1024) return (value / 1024.0 / 1024.0).ToString("0.##", Ru) + " МБ";
            if (value >= 1024L) return (value / 1024.0).ToString("0.#", Ru) + " КБ";
            return value.ToString("N0", Ru) + " Б";
        }
    }
}
