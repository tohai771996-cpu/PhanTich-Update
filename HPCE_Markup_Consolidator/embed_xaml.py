# -*- coding: utf-8 -*-
import base64
import os

xaml_path = r'd:\PhânTích& Update\HPCE_Markup_Consolidator\MainWindow.xaml'
with open(xaml_path, 'r', encoding='utf-8') as f:
    xaml_text = f.read()

b64 = base64.b64encode(xaml_text.encode('utf-8')).decode('ascii')
print('Base64 length:', len(b64))

cs_code = f'''using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Forms;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace HPCEMarkupConsolidator {{
    public class Program : Application {{
        private Window _mainWindow;
        private TextBox _txtFolder;
        private TextBox _txtExclude;
        private TextBox _txtProject;
        private TextBox _txtOutputName;
        private CheckBox _chkPdf;
        private CheckBox _chkMsg;
        private CheckBox _chkTxt;
        private ProgressBar _progressBar;
        private TextBox _txtLog;
        private Button _btnRun;
        private Button _btnOpenFile;
        private Button _btnOpenFolder;

        private string _lastGeneratedFile = "";
        private string _lastFolder = "";

        private static readonly string EMBEDDED_XAML_B64 = "{b64}";

        [STAThread]
        public static void Main() {{
            try {{
                var app = new Program();
                app.InitializeComponent();
                app.Run();
            }} catch (Exception ex) {{
                try {{
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"), ex.ToString());
                }} catch {{}}
                MessageBox.Show(ex.ToString(), "WPF Crash Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }}
        }}

        private void InitializeComponent() {{
            byte[] xamlBytes = Convert.FromBase64String(EMBEDDED_XAML_B64);
            using (var ms = new MemoryStream(xamlBytes)) {{
                _mainWindow = (Window)XamlReader.Load(ms);
            }}

            _txtFolder = (TextBox)_mainWindow.FindName("txtFolder");
            _txtExclude = (TextBox)_mainWindow.FindName("txtExclude");
            _txtProject = (TextBox)_mainWindow.FindName("txtProject");
            _txtOutputName = (TextBox)_mainWindow.FindName("txtOutputName");
            _chkPdf = (CheckBox)_mainWindow.FindName("chkPdf");
            _chkMsg = (CheckBox)_mainWindow.FindName("chkMsg");
            _chkTxt = (CheckBox)_mainWindow.FindName("chkTxt");
            _progressBar = (ProgressBar)_mainWindow.FindName("progressBar");
            _txtLog = (TextBox)_mainWindow.FindName("txtLog");
            _btnRun = (Button)_mainWindow.FindName("btnRun");
            _btnOpenFile = (Button)_mainWindow.FindName("btnOpenFile");
            _btnOpenFolder = (Button)_mainWindow.FindName("btnOpenFolder");
            var btnBrowse = (Button)_mainWindow.FindName("btnBrowse");

            string defaultFolder = @"C:\\Users\\HAI\\HPCE Pty Ltd\\Projects - Documents\\HPCE\\261125_GWH - Hunter Precast\\ACAD\\Incoming\\Hunter Precast\\Solace\\3.Shop Drawing\\Ground Floor\\10.11.26 Review GF reIFA\\Combine";
            if (Directory.Exists(defaultFolder)) {{
                _txtFolder.Text = defaultFolder;
            }} else {{
                _txtFolder.Text = AppDomain.CurrentDomain.BaseDirectory;
            }}

            btnBrowse.Click += (s, e) => OnBrowseFolder();
            _btnRun.Click += (s, e) => OnStartConsolidation();
            _btnOpenFile.Click += (s, e) => OnOpenFile();
            _btnOpenFolder.Click += (s, e) => OnOpenFolder();

            AppendLog("Hệ thống sẵn sàng! Vui lòng chọn thư mục chứa hồ sơ review và bấm 'BẮT ĐẦU TỔNG HỢP EXCEL'.");
            _mainWindow.Show();
        }}

        private void AppendLog(string message) {{
            _mainWindow.Dispatcher.Invoke(new Action(() => {{
                _txtLog.AppendText(message + "\\r\\n");
                _txtLog.ScrollToEnd();
            }}));
        }}

        private void SetProgress(double val) {{
            _mainWindow.Dispatcher.Invoke(new Action(() => {{
                _progressBar.Value = val;
            }}));
        }}

        private void OnBrowseFolder() {{
            var dlg = new FolderBrowserDialog();
            dlg.Description = "Chọn thư mục chứa hồ sơ review (PDF, MSG, EML...)";
            dlg.ShowNewFolderButton = false;
            if (Directory.Exists(_txtFolder.Text)) {{
                dlg.SelectedPath = _txtFolder.Text;
            }}
            if (dlg.ShowDialog() == DialogResult.OK) {{
                _txtFolder.Text = dlg.SelectedPath;
                AppendLog("Đã chọn thư mục: " + dlg.SelectedPath);
            }}
        }}

        private void OnStartConsolidation() {{
            string folder = _txtFolder.Text.Trim();
            if (!Directory.Exists(folder)) {{
                MessageBox.Show("Vui lòng chọn thư mục review hợp lệ!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }}

            string exclude = _txtExclude.Text.Trim();
            string projName = _txtProject.Text.Trim();
            string outName = _txtOutputName.Text.Trim();
            if (!outName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) {{
                outName += ".xlsx";
            }}

            _lastFolder = folder;
            _lastGeneratedFile = Path.Combine(folder, outName);

            _btnRun.IsEnabled = false;
            _btnOpenFile.IsEnabled = false;
            _btnOpenFolder.IsEnabled = false;
            SetProgress(10);

            AppendLog("\\r\\n============================================================");
            AppendLog("Khởi động tiến trình tổng hợp review markups...");
            AppendLog("Thư mục: " + folder);
            AppendLog("Tác giả loại trừ: " + exclude);

            ThreadPool.QueueUserWorkItem((state) => {{
                ExecutePythonConsolidator(folder, exclude, outName, projName);
            }});
        }}

        private void ExecutePythonConsolidator(string folder, string exclude, string outName, string projName) {{
            try {{
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string scriptPath = Path.Combine(baseDir, "main.py");
                if (!File.Exists(scriptPath)) {{
                    scriptPath = @"d:\\PhânTích& Update\\HPCE_Markup_Consolidator\\main.py";
                }}

                if (!File.Exists(scriptPath)) {{
                    AppendLog("❌ Lỗi: Không tìm thấy file script main.py tại: " + scriptPath);
                    _mainWindow.Dispatcher.Invoke(new Action(() => {{ _btnRun.IsEnabled = true; }}));
                    return;
                }}

                SetProgress(30);

                var psi = new ProcessStartInfo();
                psi.FileName = "py.exe";
                psi.Arguments = string.Format("\\\"{{0}}\\\" --cli -f \\\"{{1}}\\\" -e \\\"{{2}}\\\" -o \\\"{{3}}\\\" -p \\\"{{4}}\\\"", 
                    scriptPath, folder, exclude, outName, projName);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                Process proc = null;
                try {{
                    proc = Process.Start(psi);
                }} catch {{
                    psi.FileName = "python.exe";
                    proc = Process.Start(psi);
                }}

                if (proc == null) {{
                    AppendLog("❌ Lỗi: Không thể khởi chạy tiến trình Python.");
                    _mainWindow.Dispatcher.Invoke(new Action(() => {{ _btnRun.IsEnabled = true; }}));
                    return;
                }}

                SetProgress(50);

                while (!proc.StandardOutput.EndOfStream) {{
                    string line = proc.StandardOutput.ReadLine();
                    if (!string.IsNullOrEmpty(line)) {{
                        AppendLog(line);
                        if (line.Contains("Tìm thấy:")) SetProgress(65);
                        if (line.Contains("Đang gom nhóm")) SetProgress(80);
                        if (line.Contains("Đang xuất file")) SetProgress(90);
                    }}
                }}

                string err = proc.StandardError.ReadToEnd();
                proc.WaitForExit();

                if (!string.IsNullOrEmpty(err)) {{
                    AppendLog("Ghi chú tiến trình: " + err);
                }}

                if (proc.ExitCode == 0 && File.Exists(_lastGeneratedFile)) {{
                    SetProgress(100);
                    AppendLog("✅ HOÀN TẤT THÀNH CÔNG! File đã được tạo hoàn chỉnh.");
                    AppendLog("Đường dẫn file: " + _lastGeneratedFile);
                    AppendLog("============================================================");

                    _mainWindow.Dispatcher.Invoke(new Action(() => {{
                        _btnRun.IsEnabled = true;
                        _btnOpenFile.IsEnabled = true;
                        _btnOpenFolder.IsEnabled = true;

                        var res = MessageBox.Show(
                            "Đã xuất thành công file Excel tổng hợp:\\n\\n" + Path.GetFileName(_lastGeneratedFile) + 
                            "\\n\\nBạn có muốn mở file Excel ngay bây giờ không?",
                            "Xuất Thành Công - HPCE",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Information);

                        if (res == MessageBoxResult.Yes) {{
                            OnOpenFile();
                        }}
                    }}));
                }} else {{
                    AppendLog("❌ Quá trình kết xuất thất bại hoặc mã lỗi: " + proc.ExitCode);
                    _mainWindow.Dispatcher.Invoke(new Action(() => {{ _btnRun.IsEnabled = true; }}));
                }}

            }} catch (Exception ex) {{
                AppendLog("❌ Ngoại lệ hệ thống: " + ex.Message);
                _mainWindow.Dispatcher.Invoke(new Action(() => {{ _btnRun.IsEnabled = true; }}));
            }}
        }}

        private void OnOpenFile() {{
            if (!string.IsNullOrEmpty(_lastGeneratedFile) && File.Exists(_lastGeneratedFile)) {{
                try {{
                    Process.Start(_lastGeneratedFile);
                }} catch (Exception ex) {{
                    MessageBox.Show("Không thể mở file: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }}
            }}
        }}

        private void OnOpenFolder() {{
            if (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) {{
                try {{
                    Process.Start("explorer.exe", "\\\"" + _lastFolder + "\\\"");
                }} catch (Exception ex) {{
                    MessageBox.Show("Không thể mở thư mục: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }}
            }}
        }}
    }}
}}
'''

cs_path = r'd:\PhânTích& Update\HPCE_Markup_Consolidator\AppWpf.cs'
with open(cs_path, 'w', encoding='utf-8') as f:
    f.write(cs_code)
print('Generated AppWpf.cs with Embedded XAML successfully!')
