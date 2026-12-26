using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexQuota
{
    public static class AntigravityQuotaParser
    {
        public static QuotaSnapshot Parse(string json)
        {
            if (String.IsNullOrWhiteSpace(json)) throw new FormatException("Antigravity returned empty output.");
            IDictionary<string, object> root_;
            try
            {
                var serializer_ = new JavaScriptSerializer { MaxJsonLength = 2097152, RecursionLimit = 64 };
                root_ = serializer_.DeserializeObject(json) as IDictionary<string, object>;
                if (root_ == null) throw new FormatException();
            }
            catch (Exception exception_)
            {
                if (exception_ is OutOfMemoryException || exception_ is StackOverflowException) throw;
                throw new FormatException("Antigravity returned an invalid JSON response.");
            }

            string status_ = QuotaParser.Text(root_, "status");
            if (!String.IsNullOrWhiteSpace(status_) && !String.Equals(status_, "SUCCESS", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Antigravity usage command failed (" + status_ + ").");
            }

            var command_ = QuotaParser.Get(root_, "command") as IDictionary<string, object>;
            var data_ = command_ != null ? QuotaParser.Get(command_, "data") as IDictionary<string, object> : null;
            var groups_ = data_ != null ? QuotaParser.Get(data_, "groups") as IList : null;
            if (groups_ == null) throw new FormatException("Antigravity usage groups are missing.");

            IDictionary<string, object> selectedGroup_ = null;
            foreach (object groupObj_ in groups_)
            {
                var group_ = groupObj_ as IDictionary<string, object>;
                if (group_ == null) continue;
                string name_ = QuotaParser.Text(group_, "name") ?? "";
                if (name_.IndexOf("gemini", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    selectedGroup_ = group_;
                    break;
                }
            }
            if (selectedGroup_ == null)
            {
                foreach (object groupObj_ in groups_)
                {
                    var group_ = groupObj_ as IDictionary<string, object>;
                    if (group_ == null) continue;
                    var candidateBuckets_ = QuotaParser.Get(group_, "buckets") as IList;
                    if (candidateBuckets_ == null) continue;
                    foreach (object bucketObj_ in candidateBuckets_)
                    {
                        var bucket_ = bucketObj_ as IDictionary<string, object>;
                        string bucketId_ = QuotaParser.Text(bucket_, "id") ?? "";
                        if (bucketId_.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase))
                        {
                            selectedGroup_ = group_;
                            break;
                        }
                    }
                    if (selectedGroup_ != null) break;
                }
            }
            if (selectedGroup_ == null) throw new FormatException("Gemini quota group was not found.");

            var buckets_ = QuotaParser.Get(selectedGroup_, "buckets") as IList;
            if (buckets_ == null) throw new FormatException("Gemini quota buckets are missing.");

            var snapshot_ = new QuotaSnapshot
            {
                ProviderId = "antigravity",
                LimitId = "antigravity",
                AccountLabel = "Antigravity",
                PlanType = QuotaParser.Text(root_, "plan_tier"),
                UpdatedAt = DateTimeOffset.UtcNow
            };

            string email_ = QuotaParser.Text(root_, "email");
            if (!String.IsNullOrWhiteSpace(email_)) snapshot_.AccountLabel = MaskEmail(email_);

            foreach (object bucketObj_ in buckets_)
            {
                var bucket_ = bucketObj_ as IDictionary<string, object>;
                if (bucket_ == null) throw new FormatException("Gemini quota bucket is invalid.");
                object disabledValue_ = QuotaParser.Get(bucket_, "disabled");
                if (disabledValue_ is bool && (bool)disabledValue_) continue;

                string id_ = (QuotaParser.Text(bucket_, "id") ?? "").Trim();
                string windowName_ = (QuotaParser.Text(bucket_, "window") ?? "").Trim();
                int durationMins_ = ResolveDurationMins(id_, windowName_);
                if (durationMins_ == 0) continue;

                object fractionValue_ = QuotaParser.Get(bucket_, "remaining_fraction");
                if (fractionValue_ == null) continue;
                double remainingFraction_ = ReadNumber(fractionValue_);
                if (remainingFraction_ < 0 || remainingFraction_ > 1)
                    throw new FormatException("Gemini remaining_fraction is out of range.");

                double usedPercent_ = Math.Max(0.0, Math.Min(100.0, (1.0 - remainingFraction_) * 100.0));
                DateTimeOffset? resetsAt_ = ParseResetTime(QuotaParser.Text(bucket_, "reset_time"));
                var window_ = new QuotaWindow
                {
                    UsedPercent = usedPercent_,
                    WindowDurationMins = durationMins_,
                    ResetsAt = resetsAt_
                };

                if (durationMins_ == 300)
                {
                    if (snapshot_.FiveHour != null) throw new FormatException("Gemini returned duplicate five-hour quota windows.");
                    snapshot_.FiveHour = window_;
                }
                else
                {
                    if (snapshot_.Weekly != null) throw new FormatException("Gemini returned duplicate weekly quota windows.");
                    snapshot_.Weekly = window_;
                }
            }
            return snapshot_;
        }

        private static int ResolveDurationMins(string id, string windowName)
        {
            if (String.Equals(windowName, "weekly", StringComparison.OrdinalIgnoreCase)
                || String.Equals(id, "gemini-weekly", StringComparison.OrdinalIgnoreCase)
                || id.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase))
                return 10080;

            if (String.Equals(windowName, "5h", StringComparison.OrdinalIgnoreCase)
                || String.Equals(windowName, "five_hour", StringComparison.OrdinalIgnoreCase)
                || String.Equals(windowName, "five-hour", StringComparison.OrdinalIgnoreCase)
                || String.Equals(id, "gemini-5h", StringComparison.OrdinalIgnoreCase)
                || id.EndsWith("-5h", StringComparison.OrdinalIgnoreCase))
                return 300;

            return 0;
        }

        private static DateTimeOffset? ParseResetTime(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            DateTimeOffset parsed_;
            if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed_))
                throw new FormatException("Gemini reset_time is invalid.");
            return parsed_;
        }

        private static double ReadNumber(object value)
        {
            if (!(value is int || value is long || value is decimal || value is double || value is float || value is short || value is byte))
                throw new FormatException("Gemini quota contains an invalid numeric field.");
            double number_;
            try { number_ = Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch { throw new FormatException("Gemini quota contains an invalid numeric field."); }
            if (Double.IsNaN(number_) || Double.IsInfinity(number_))
                throw new FormatException("Gemini quota contains an invalid numeric field.");
            return number_;
        }

        private static string MaskEmail(string email)
        {
            if (String.IsNullOrWhiteSpace(email)) return "Antigravity";
            int at_ = email.IndexOf('@');
            if (at_ <= 0) return "Antigravity";
            return email.Substring(0, 1) + "***" + email.Substring(at_);
        }
    }

    public static class AntigravityLocator
    {
        public static string Find(string explicitPath)
        {
            if (!String.IsNullOrWhiteSpace(explicitPath))
            {
                string extension_ = Path.GetExtension(explicitPath);
                if (File.Exists(explicitPath) && (String.Equals(extension_, ".exe", StringComparison.OrdinalIgnoreCase) || String.Equals(extension_, ".cmd", StringComparison.OrdinalIgnoreCase)))
                    return Path.GetFullPath(explicitPath);
                throw new InvalidOperationException("指定的 Antigravity CLI (agy) 不存在，请在设置中重新选择。");
            }

            string localPath_ = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string profileLocalPath_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
            string[] candidates_ = new[]
            {
                Path.Combine(localPath_, "agy", "bin", "agy.exe"),
                Path.Combine(profileLocalPath_, "agy", "bin", "agy.exe")
            };
            foreach (string candidate_ in candidates_)
            {
                if (!String.IsNullOrWhiteSpace(candidate_) && File.Exists(candidate_)) return candidate_;
            }

            string pathEnv_ = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string directory_ in pathEnv_.Split(Path.PathSeparator))
            {
                try
                {
                    string trimmed_ = directory_.Trim().Trim('"');
                    if (String.IsNullOrEmpty(trimmed_)) continue;
                    string exePath_ = Path.Combine(trimmed_, "agy.exe");
                    if (File.Exists(exePath_)) return exePath_;
                    string cmdPath_ = Path.Combine(trimmed_, "agy.cmd");
                    if (File.Exists(cmdPath_)) return cmdPath_;
                }
                catch (ArgumentException) { }
            }
            throw new InvalidOperationException("未找到 Antigravity CLI (agy.exe)。请先安装并登录，或在设置中指定路径。");
        }
    }

    public sealed class AntigravityQuotaClient : IQuotaProvider
    {
        public string ProviderId { get { return "antigravity"; } }
        public string DisplayName { get { return "Antigravity"; } }

        private string executablePath;
        private int timeoutMs;
        private volatile bool disposed;

        public AntigravityQuotaClient(string executablePath, int timeoutMs)
        {
            this.executablePath = executablePath;
            this.timeoutMs = timeoutMs > 0 ? timeoutMs : 15000;
        }

        public AntigravityQuotaClient(string executablePath)
            : this(executablePath, 15000)
        {
        }

        public void SetExecutablePath(string path)
        {
            executablePath = path;
        }

        public Task<QuotaSnapshot> ReadQuotaAsync()
        {
            return Task.Run<QuotaSnapshot>(() => ReadQuotaBlocking());
        }

        private QuotaSnapshot ReadQuotaBlocking()
        {
            if (disposed) throw new ObjectDisposedException("AntigravityQuotaClient");
            if (String.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
                throw new FileNotFoundException("Antigravity CLI executable was not found.");

            bool isCmd_ = String.Equals(Path.GetExtension(executablePath), ".cmd", StringComparison.OrdinalIgnoreCase);
            var startInfo_ = new ProcessStartInfo
            {
                FileName = isCmd_ ? (Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe") : executablePath,
                Arguments = isCmd_ ? "/d /s /c \"\"" + executablePath + "\" usage --json\"" : "usage --json",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };

            using (var process_ = new Process { StartInfo = startInfo_ })
            {
                try
                {
                    if (!process_.Start()) throw new InvalidOperationException("Could not start Antigravity CLI.");
                }
                catch (Exception ex_)
                {
                    if (ex_ is OutOfMemoryException || ex_ is StackOverflowException) throw;
                    throw new InvalidOperationException("Could not start Antigravity CLI.");
                }

                Task<string> stdoutTask_ = process_.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask_ = process_.StandardError.ReadToEndAsync();

                if (!process_.WaitForExit(timeoutMs))
                {
                    try { process_.Kill(); } catch { }
                    throw new TimeoutException("Antigravity usage command timed out.");
                }

                Task.WaitAll(new Task[] { stdoutTask_, stderrTask_ }, 2000);
                if (process_.ExitCode != 0)
                    throw new InvalidOperationException("Antigravity usage command failed (" + process_.ExitCode.ToString(CultureInfo.InvariantCulture) + ").");

                string output_ = stdoutTask_.IsCompleted ? stdoutTask_.Result : "";
                return AntigravityQuotaParser.Parse(output_);
            }
        }

        public void Dispose()
        {
            disposed = true;
        }
    }
}
