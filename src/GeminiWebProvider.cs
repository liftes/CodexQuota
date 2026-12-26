using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexQuota
{
    public sealed class GeminiLoginRequiredException : InvalidOperationException
    {
        public GeminiLoginRequiredException(string message) : base(message) { }
    }

    public static class GeminiWebQuotaParser
    {
        public static QuotaSnapshot Parse(string json)
        {
            if (String.IsNullOrWhiteSpace(json))
                throw new FormatException("Gemini helper returned empty output.");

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
                throw new FormatException("Gemini helper returned an invalid JSON response.");
            }

            string status_ = (QuotaParser.Text(root_, "status") ?? "").Trim().ToLowerInvariant();
            if (status_ == "needs_login")
                throw new GeminiLoginRequiredException("Gemini 网页端尚未登录或会话已过期，请在设置中点击“登录 Gemini 账号”。");
            if (status_ == "error")
            {
                string message_ = QuotaParser.Text(root_, "message") ?? "Gemini helper failed.";
                throw new InvalidOperationException(message_);
            }
            if (!String.IsNullOrEmpty(status_) && status_ != "ok" && status_ != "success")
                throw new FormatException("Gemini helper returned an unknown status.");

            var snapshot_ = new QuotaSnapshot
            {
                ProviderId = "gemini",
                LimitId = "gemini-web",
                AccountLabel = MaskLabel(QuotaParser.Text(root_, "account")),
                PlanType = QuotaParser.Text(root_, "plan"),
                UpdatedAt = ParseTimestamp(QuotaParser.Get(root_, "timestamp")) ?? DateTimeOffset.UtcNow
            };

            object currentUsed_ = QuotaParser.Get(root_, "currentUsed");
            if (currentUsed_ != null)
            {
                DateTimeOffset? currentReset_ = ParseTimestamp(QuotaParser.Get(root_, "currentResetAt"))
                    ?? ParseResetText(QuotaParser.Text(root_, "currentResetText"), snapshot_.UpdatedAt);
                snapshot_.FiveHour = new QuotaWindow
                {
                    UsedPercent = ReadPercent(currentUsed_, "currentUsed"),
                    WindowDurationMins = 300,
                    ResetsAt = currentReset_
                };
            }

            object weeklyUsed_ = QuotaParser.Get(root_, "weeklyUsed");
            if (weeklyUsed_ != null)
            {
                DateTimeOffset? weeklyReset_ = ParseTimestamp(QuotaParser.Get(root_, "weeklyResetAt"))
                    ?? ParseResetText(QuotaParser.Text(root_, "weeklyResetText"), snapshot_.UpdatedAt);
                snapshot_.Weekly = new QuotaWindow
                {
                    UsedPercent = ReadPercent(weeklyUsed_, "weeklyUsed"),
                    WindowDurationMins = 10080,
                    ResetsAt = weeklyReset_
                };
            }

            if (snapshot_.FiveHour == null && snapshot_.Weekly == null)
                throw new FormatException("Gemini usage page did not contain recognizable quota values.");

            return snapshot_;
        }

        private static double ReadPercent(object value, string fieldName)
        {
            if (!(value is int || value is long || value is decimal || value is double || value is float || value is short || value is byte))
                throw new FormatException("Gemini field " + fieldName + " is not numeric.");
            double number_;
            try { number_ = Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch { throw new FormatException("Gemini field " + fieldName + " is invalid."); }
            if (Double.IsNaN(number_) || Double.IsInfinity(number_) || number_ < 0 || number_ > 100)
                throw new FormatException("Gemini field " + fieldName + " is out of range (0-100).");
            return number_;
        }

        private static DateTimeOffset? ParseTimestamp(object value)
        {
            if (value == null) return null;
            if (value is int || value is long || value is decimal || value is double || value is float || value is short || value is byte)
            {
                double raw_;
                try { raw_ = Convert.ToDouble(value, CultureInfo.InvariantCulture); }
                catch { throw new FormatException("Gemini timestamp is invalid."); }
                if (Double.IsNaN(raw_) || Double.IsInfinity(raw_) || raw_ <= 0) return null;
                long unixMs_ = raw_ > 100000000000.0 ? (long)Math.Round(raw_) : (long)Math.Round(raw_ * 1000.0);
                return new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(unixMs_);
            }
            string text_ = value as string;
            if (String.IsNullOrWhiteSpace(text_)) return null;
            DateTimeOffset parsed_;
            if (!DateTimeOffset.TryParse(text_, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed_))
                throw new FormatException("Gemini reset timestamp is invalid.");
            return parsed_;
        }

        public static DateTimeOffset? ParseResetText(string text, DateTimeOffset referenceUtc)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            string cleaned_ = text.Trim();
            DateTimeOffset refLocal_ = referenceUtc.ToLocalTime();

            Match cnDate_ = Regex.Match(cleaned_, @"(\d{1,2})\u6708(\d{1,2})\u65e5\s*(\d{1,2}):(\d{2})(?::(\d{2}))?");
            if (cnDate_.Success)
            {
                int month_ = Int32.Parse(cnDate_.Groups[1].Value, CultureInfo.InvariantCulture);
                int day_ = Int32.Parse(cnDate_.Groups[2].Value, CultureInfo.InvariantCulture);
                int hour_ = Int32.Parse(cnDate_.Groups[3].Value, CultureInfo.InvariantCulture);
                int minute_ = Int32.Parse(cnDate_.Groups[4].Value, CultureInfo.InvariantCulture);
                int second_ = cnDate_.Groups[5].Success ? Int32.Parse(cnDate_.Groups[5].Value, CultureInfo.InvariantCulture) : 0;
                DateTimeOffset? resolved_ = BuildLocalDateTime(refLocal_.Year, month_, day_, hour_, minute_, second_);
                if (!resolved_.HasValue) return null;
                if ((refLocal_ - resolved_.Value).TotalDays > 180)
                    resolved_ = BuildLocalDateTime(refLocal_.Year + 1, month_, day_, hour_, minute_, second_);
                return resolved_.HasValue ? resolved_.Value.ToUniversalTime() : (DateTimeOffset?)null;
            }

            Match timeOnly_ = Regex.Match(cleaned_, @"^(\d{1,2}):(\d{2})(?::(\d{2}))?$");
            if (timeOnly_.Success)
            {
                int hour_ = Int32.Parse(timeOnly_.Groups[1].Value, CultureInfo.InvariantCulture);
                int minute_ = Int32.Parse(timeOnly_.Groups[2].Value, CultureInfo.InvariantCulture);
                int second_ = timeOnly_.Groups[3].Success ? Int32.Parse(timeOnly_.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
                DateTimeOffset? resolved_ = BuildLocalDateTime(refLocal_.Year, refLocal_.Month, refLocal_.Day, hour_, minute_, second_);
                if (!resolved_.HasValue) return null;
                if ((refLocal_ - resolved_.Value).TotalMinutes > 1)
                    resolved_ = resolved_.Value.AddDays(1);
                return resolved_.Value.ToUniversalTime();
            }

            DateTimeOffset fallback_;
            if (DateTimeOffset.TryParse(cleaned_, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out fallback_))
                return fallback_.ToUniversalTime();
            return null;
        }

        private static DateTimeOffset? BuildLocalDateTime(int year, int month, int day, int hour, int minute, int second)
        {
            if (month < 1 || month > 12 || hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59) return null;
            int maxDay_ = DateTime.DaysInMonth(year, month);
            if (day < 1 || day > maxDay_) return null;
            DateTime local_ = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local);
            return new DateTimeOffset(local_);
        }

        private static string MaskLabel(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "Gemini Web";
            int at_ = value.IndexOf('@');
            if (at_ <= 0) return value.Trim();
            return value.Substring(0, 1) + "***" + value.Substring(at_);
        }
    }

    public static class GeminiWebHelperLocator
    {
        public static string Find(string explicitPath)
        {
            if (!String.IsNullOrWhiteSpace(explicitPath))
            {
                if (File.Exists(explicitPath) && String.Equals(Path.GetExtension(explicitPath), ".exe", StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(explicitPath);
                throw new InvalidOperationException("指定的 GeminiWebHelper.exe 不存在，请在设置中重新选择。");
            }

            string baseDir_ = AppDomain.CurrentDomain.BaseDirectory ?? "";
            string parentDir_ = baseDir_;
            try
            {
                DirectoryInfo parent_ = Directory.GetParent(baseDir_.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent_ != null) parentDir_ = parent_.FullName;
            }
            catch { }

            string[] candidates_ = new[]
            {
                Path.Combine(baseDir_, "GeminiWebHelper.exe"),
                Path.Combine(baseDir_, "GeminiWebHelper", "GeminiWebHelper.exe"),
                Path.Combine(parentDir_, "GeminiWebHelper", "bin", "Release", "net48", "GeminiWebHelper.exe"),
                Path.Combine(parentDir_, "GeminiWebHelper", "bin", "Release", "GeminiWebHelper.exe")
            };
            foreach (string candidate_ in candidates_)
            {
                if (!String.IsNullOrWhiteSpace(candidate_) && File.Exists(candidate_))
                    return Path.GetFullPath(candidate_);
            }
            throw new InvalidOperationException("未找到 GeminiWebHelper.exe。请先构建 GeminiWebHelper，或在设置中指定路径。");
        }
    }

    public sealed class GeminiWebQuotaClient : IQuotaProvider
    {
        public string ProviderId { get { return "gemini"; } }
        public string DisplayName { get { return "Gemini"; } }

        private string executablePath;
        private int timeoutMs;
        private volatile bool disposed;

        public GeminiWebQuotaClient(string executablePath, int timeoutMs)
        {
            this.executablePath = executablePath;
            this.timeoutMs = timeoutMs > 0 ? timeoutMs : 45000;
        }

        public GeminiWebQuotaClient(string executablePath)
            : this(executablePath, 45000)
        {
        }

        public void SetExecutablePath(string path)
        {
            executablePath = path;
        }

        public static void LaunchLogin(string executablePath)
        {
            string resolved_ = GeminiWebHelperLocator.Find(executablePath);
            var startInfo_ = new ProcessStartInfo
            {
                FileName = resolved_,
                Arguments = "--login",
                UseShellExecute = true
            };
            Process.Start(startInfo_);
        }

        public Task<QuotaSnapshot> ReadQuotaAsync()
        {
            return Task.Run<QuotaSnapshot>(() => ReadQuotaBlocking());
        }

        private QuotaSnapshot ReadQuotaBlocking()
        {
            if (disposed) throw new ObjectDisposedException("GeminiWebQuotaClient");
            if (String.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
                throw new FileNotFoundException("GeminiWebHelper.exe was not found.");

            var startInfo_ = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = "--fetch",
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
                    if (!process_.Start()) throw new InvalidOperationException("Could not start GeminiWebHelper.");
                }
                catch (Exception ex_)
                {
                    if (ex_ is OutOfMemoryException || ex_ is StackOverflowException) throw;
                    throw new InvalidOperationException("Could not start GeminiWebHelper.");
                }

                Task<string> stdoutTask_ = process_.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask_ = process_.StandardError.ReadToEndAsync();

                if (!process_.WaitForExit(timeoutMs))
                {
                    try { process_.Kill(); } catch { }
                    throw new TimeoutException("GeminiWebHelper timed out.");
                }

                Task.WaitAll(new Task[] { stdoutTask_, stderrTask_ }, 2000);
                string output_ = stdoutTask_.IsCompleted ? stdoutTask_.Result : "";
                if (!String.IsNullOrWhiteSpace(output_))
                    return GeminiWebQuotaParser.Parse(output_);

                if (process_.ExitCode != 0)
                    throw new InvalidOperationException("GeminiWebHelper failed (" + process_.ExitCode.ToString(CultureInfo.InvariantCulture) + ").");

                return GeminiWebQuotaParser.Parse(output_);
            }
        }

        public void Dispose()
        {
            disposed = true;
        }
    }
}
