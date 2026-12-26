using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GeminiWebHelper
{
    internal static class Program
    {
        private const string UsageUrl = "https://gemini.google.com/usage";

        private static string DataFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CodexQuota",
                    "GeminiWebView2");
            }
        }

        private static void WriteUtf8Stdout(string text)
        {
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(text);
                using (Stream stdout = Console.OpenStandardOutput())
                {
                    stdout.Write(bytes, 0, bytes.Length);
                    stdout.Flush();
                }
            }
            catch
            {
                try { Console.Write(text); } catch { }
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool loginMode = args.Length > 0 && string.Equals(args[0], "--login", StringComparison.OrdinalIgnoreCase);
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new HelperForm(loginMode))
                {
                    Application.Run(form);
                    return form.ExitCode;
                }
            }
            catch (Exception ex)
            {
                if (loginMode)
                {
                    MessageBox.Show("GeminiWebHelper failed: " + ex.Message, "GeminiWebHelper");
                }
                else
                {
                    WriteUtf8Stdout(new JavaScriptSerializer().Serialize(new { status = "error", stage = "main", message = ex.Message }));
                }
                return 1;
            }
        }

        private sealed class HelperForm : Form
        {
            private readonly bool loginMode;
            private readonly WebView2 webView;
            private readonly Timer timeoutTimer;
            private readonly Timer pollTimer;
            private bool completed;
            private int pollAttempts;
            private string stage = "created";
            private string lastUrl = "";
            private string lastTextSample = "";

            public int ExitCode { get; private set; }

            public HelperForm(bool loginMode)
            {
                this.loginMode = loginMode;
                ExitCode = 1;
                Text = loginMode ? "登录 Gemini 账号（完成后关闭窗口）" : "GeminiWebHelper";
                Width = loginMode ? 1040 : 1200;
                Height = loginMode ? 760 : 800;
                ShowInTaskbar = loginMode;
                StartPosition = loginMode ? FormStartPosition.CenterScreen : FormStartPosition.Manual;
                if (!loginMode)
                {
                    FormBorderStyle = FormBorderStyle.FixedToolWindow;
                    Opacity = 0;
                    Location = new System.Drawing.Point(-32000, -32000);
                }

                webView = new WebView2 { Dock = DockStyle.Fill };
                Controls.Add(webView);

                timeoutTimer = new Timer { Interval = loginMode ? 600000 : 35000 };
                timeoutTimer.Tick += (_, __) =>
                {
                    if (!loginMode)
                    {
                        FinishJson(new
                        {
                            status = "error",
                            stage = stage,
                            url = lastUrl,
                            sample = lastTextSample,
                            message = "Timeout at stage: " + stage
                        }, 1);
                    }
                    else
                    {
                        Close();
                    }
                };

                pollTimer = new Timer { Interval = 1000 };
                pollTimer.Tick += async (_, __) => await TryExtractAsync();

                Load += async (_, __) => await InitializeAsync();
            }

            private async Task InitializeAsync()
            {
                timeoutTimer.Start();
                try
                {
                    stage = "init_dir";
                    Directory.CreateDirectory(DataFolder);

                    stage = "create_env";
                    var env = await CoreWebView2Environment.CreateAsync(null, DataFolder);

                    stage = "ensure_webview";
                    await webView.EnsureCoreWebView2Async(env);

                    webView.CoreWebView2.Settings.AreDevToolsEnabled = loginMode;
                    webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                    webView.CoreWebView2.NavigationCompleted += (_, e) =>
                    {
                        if (webView.CoreWebView2 != null) lastUrl = webView.CoreWebView2.Source ?? "";
                        if (!e.IsSuccess)
                        {
                            if (!loginMode)
                            {
                                FinishJson(new
                                {
                                    status = "error",
                                    stage = "nav_failed",
                                    url = lastUrl,
                                    message = "Navigation failed: " + e.WebErrorStatus
                                }, 1);
                            }
                            return;
                        }
                        if (!loginMode && !pollTimer.Enabled)
                        {
                            stage = "polling";
                            pollAttempts = 0;
                            pollTimer.Start();
                        }
                    };

                    stage = "navigating";
                    webView.CoreWebView2.Navigate(UsageUrl);
                }
                catch (Exception ex)
                {
                    if (!loginMode)
                    {
                        FinishJson(new { status = "error", stage = stage, message = ex.Message }, 1);
                    }
                    else
                    {
                        MessageBox.Show(this, "WebView2 init failed (" + stage + "): " + ex.Message, "GeminiWebHelper");
                    }
                }
            }

            private async Task TryExtractAsync()
            {
                if (completed) return;
                pollAttempts++;
                try
                {
                    string url = webView.CoreWebView2.Source ?? "";
                    lastUrl = url;
                    if (url.IndexOf("accounts.google.com", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        FinishJson(new { status = "needs_login", url = url }, 2);
                        return;
                    }

                    string script = @"(function(){
                        try {
                            var text = (document.body && document.body.innerText) ? document.body.innerText : '';
                            var sample = text.replace(/\s+/g, ' ').slice(0, 320);
                            if (!text || text.length < 20) return JSON.stringify({ pending: true, sample: sample });
                            var currentMatch = text.match(/(?:当前用量|Current\s+usage|Current\s+limit)[\s\S]{0,160}?(\d{1,3}(?:\.\d+)?)\s*%/i);
                            var weeklyMatch = text.match(/(?:每周限额|Weekly\s+limit|Weekly\s+usage)[\s\S]{0,160}?(\d{1,3}(?:\.\d+)?)\s*%/i);
                            if (!currentMatch && !weeklyMatch) {
                                if (/Sign in|登录/i.test(text) && text.length < 1500) return JSON.stringify({ status: 'needs_login', sample: sample });
                                return JSON.stringify({ pending: true, sample: sample });
                            }
                            var curReset = text.match(/(?:当前用量|Current\s+usage|Current\s+limit)[\s\S]{0,200}?(?:重置时间|Resets?(?:\s+at)?)\s*[:：]\s*([^\n\r]+)/i);
                            var wkReset = text.match(/(?:每周限额|Weekly\s+limit|Weekly\s+usage)[\s\S]{0,200}?(?:重置时间|Resets?(?:\s+at)?)\s*[:：]\s*([^\n\r]+)/i);
                            return JSON.stringify({
                                status: 'ok',
                                currentUsed: currentMatch ? parseFloat(currentMatch[1]) : null,
                                weeklyUsed: weeklyMatch ? parseFloat(weeklyMatch[1]) : null,
                                currentResetText: curReset ? curReset[1].trim() : null,
                                weeklyResetText: wkReset ? wkReset[1].trim() : null,
                                timestamp: Date.now()
                            });
                        } catch (e) {
                            return JSON.stringify({ status: 'error', message: String(e) });
                        }
                    })()";

                    string rawResult = await webView.CoreWebView2.ExecuteScriptAsync(script);
                    var serializer = new JavaScriptSerializer();
                    string innerJson = serializer.Deserialize<string>(rawResult);
                    var data = serializer.DeserializeObject(innerJson) as IDictionary<string, object>;
                    if (data == null) return;
                    if (data.ContainsKey("sample") && data["sample"] != null)
                        lastTextSample = Convert.ToString(data["sample"]);

                    if (data.ContainsKey("pending") && data["pending"] is bool && (bool)data["pending"])
                    {
                        if (pollAttempts >= 25)
                        {
                            FinishJson(new
                            {
                                status = "error",
                                stage = "extract_timeout",
                                url = lastUrl,
                                sample = lastTextSample,
                                message = "No quota percentages found on gemini.google.com/usage."
                            }, 1);
                        }
                        return;
                    }

                    string status = data.ContainsKey("status") ? Convert.ToString(data["status"]) : "error";
                    if (status == "needs_login")
                    {
                        FinishJson(new { status = "needs_login", url = lastUrl }, 2);
                        return;
                    }
                    if (status == "ok")
                    {
                        FinishRaw(innerJson, 0);
                        return;
                    }
                    FinishRaw(innerJson, 1);
                }
                catch (Exception ex)
                {
                    if (pollAttempts >= 25)
                    {
                        FinishJson(new
                        {
                            status = "error",
                            stage = "extract_exception",
                            url = lastUrl,
                            sample = lastTextSample,
                            message = ex.Message
                        }, 1);
                    }
                }
            }

            private void FinishJson(object payload, int exitCode)
            {
                FinishRaw(new JavaScriptSerializer().Serialize(payload), exitCode);
            }

            private void FinishRaw(string json, int exitCode)
            {
                if (completed) return;
                completed = true;
                pollTimer.Stop();
                timeoutTimer.Stop();
                ExitCode = exitCode;
                WriteUtf8Stdout(json);
                BeginInvoke(new Action(Close));
            }
        }
    }
}
