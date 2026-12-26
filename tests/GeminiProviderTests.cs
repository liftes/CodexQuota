using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexQuota;

internal static class GeminiProviderTests
{
    private static int count;

    private static void Check(bool condition, string message)
    {
        count++;
        if (!condition) throw new Exception(message);
    }

    private static void Reject(string json, Type expected, string message)
    {
        try { AntigravityQuotaParser.Parse(json); }
        catch (Exception ex_)
        {
            if (expected.IsInstanceOfType(ex_)) { Check(true, message); return; }
            throw new Exception("Unexpected exception for " + message + ": " + ex_.GetType().Name);
        }
        throw new Exception("Accepted invalid data: " + message);
    }

    private static int RunFakeCli(string mode)
    {
        if (mode == "fail")
        {
            Console.Error.Write("sensitive error text");
            return 2;
        }
        if (mode == "sleep")
        {
            Thread.Sleep(5000);
            return 0;
        }
        if (mode == "ok")
        {
            Console.Write("{\"status\":\"SUCCESS\",\"command\":{\"name\":\"usage\",\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":0.75,\"reset_time\":\"2027-01-01T04:14:48Z\"}]}]}}}");
            return 0;
        }
        return 1;
    }

    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "usage" && args[1] == "--json")
            return RunFakeCli(Environment.GetEnvironmentVariable("FAKE_AGY_MODE") ?? "ok");

        try
        {
            // Real agy 1.6.4 weekly-only payload captured from CLI.
            string realWeeklyOnly_ = "{\"conversation_id\":\"\",\"status\":\"SUCCESS\",\"response\":\"Gemini Models\\tWeekly Limit Remaining\\t100%\\t2027-01-01T04:14:48Z\\n\",\"duration_seconds\":0,\"num_turns\":0,\"usage\":{\"input_tokens\":0,\"output_tokens\":0,\"thinking_tokens\":0,\"cache_read_tokens\":0,\"total_tokens\":0},\"command\":{\"name\":\"usage\",\"data\":{\"description\":\"Within each group, models share a weekly limit.\",\"groups\":[{\"name\":\"Gemini Models\",\"description\":\"Models within this group: Gemini Helium, Gemini Hydrogen\",\"buckets\":[{\"id\":\"gemini-weekly\",\"name\":\"Weekly Limit Remaining\",\"window\":\"weekly\",\"remaining_fraction\":1,\"reset_time\":\"2027-01-01T04:14:48Z\"}]}]}}}";
            QuotaSnapshot weekly_ = AntigravityQuotaParser.Parse(realWeeklyOnly_);
            Check(weekly_.ProviderId == "antigravity", "ProviderId is antigravity.");
            Check(weekly_.FiveHour == null, "FiveHour remains null when absent.");
            Check(weekly_.Weekly != null && weekly_.Weekly.WindowDurationMins == 10080, "Weekly duration is 10080.");
            Check(Math.Abs(weekly_.Weekly.RemainingPercent - 100.0) < 0.001, "Weekly remaining percent is 100.");
            Check(weekly_.Weekly.ResetsAt.HasValue && weekly_.Weekly.ResetsAt.Value.Year == 2027, "Reset timestamp parsed.");

            // Both 5h and weekly windows + unrelated Claude group ignored.
            string bothWindows_ = new JavaScriptSerializer().Serialize(new
            {
                status = "SUCCESS",
                email = "alice@example.com",
                plan_tier = "Pro",
                command = new
                {
                    name = "usage",
                    data = new
                    {
                        groups = new object[]
                        {
                            new
                            {
                                name = "Claude Models",
                                buckets = new object[]
                                {
                                    new { id = "3p-weekly", window = "weekly", remaining_fraction = 0.0, reset_time = "2027-01-01T00:00:00Z" }
                                }
                            },
                            new
                            {
                                name = "Gemini Models",
                                buckets = new object[]
                                {
                                    new { id = "gemini-5h", window = "5h", remaining_fraction = 0.625, reset_time = "2026-12-25T16:00:00Z" },
                                    new { id = "gemini-weekly", window = "weekly", remaining_fraction = 0.25, reset_time = "2027-01-01T04:14:48Z" }
                                }
                            }
                        }
                    }
                }
            });
            QuotaSnapshot parsedBoth_ = AntigravityQuotaParser.Parse(bothWindows_);
            Check(parsedBoth_.FiveHour != null && Math.Abs(parsedBoth_.FiveHour.RemainingPercent - 62.5) < 0.001, "5h remaining percent is 62.5.");
            Check(parsedBoth_.Weekly != null && Math.Abs(parsedBoth_.Weekly.RemainingPercent - 25.0) < 0.001, "Weekly remaining percent is 25.");
            Check(parsedBoth_.AccountLabel == "a***@example.com", "Email masked.");
            Check(parsedBoth_.PlanType == "Pro", "Plan tier parsed.");

            // Disabled bucket skipped.
            string disabledBucket_ = "{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-5h\",\"window\":\"5h\",\"remaining_fraction\":0.5,\"disabled\":true},{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":0.8}]}]}}}";
            QuotaSnapshot disabled_ = AntigravityQuotaParser.Parse(disabledBucket_);
            Check(disabled_.FiveHour == null && disabled_.Weekly != null, "Disabled bucket ignored.");

            // Invalid payloads rejected.
            Reject("", typeof(FormatException), "Empty JSON rejected.");
            Reject("{\"status\":\"ERROR\"}", typeof(InvalidOperationException), "Non-success status rejected.");
            Reject("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Claude Models\",\"buckets\":[]}]}}}", typeof(FormatException), "Missing Gemini group rejected.");
            Reject("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":1.5}]}]}}}", typeof(FormatException), "Fraction > 1 rejected.");
            Reject("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":-0.1}]}]}}}", typeof(FormatException), "Fraction < 0 rejected.");
            Reject("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":0.5,\"reset_time\":\"not-a-date\"}]}]}}}", typeof(FormatException), "Invalid reset_time rejected.");

            // Duplicate window rejected.
            Reject("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":0.5},{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":0.4}]}]}}}", typeof(FormatException), "Duplicate weekly rejected.");

            // Fallback group lookup by bucket id prefix.
            string idFallback_ = "{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Default\",\"buckets\":[{\"id\":\"gemini-weekly\",\"window\":\"weekly\",\"remaining_fraction\":0.9}]}]}}}";
            QuotaSnapshot fallback_ = AntigravityQuotaParser.Parse(idFallback_);
            Check(fallback_.Weekly != null && Math.Abs(fallback_.Weekly.RemainingPercent - 90.0) < 0.001, "Fallback by bucket id prefix works.");

            // Simulated CLI execution: ok, fail, timeout.
            string selfExe_ = typeof(GeminiProviderTests).Assembly.Location;
            Environment.SetEnvironmentVariable("FAKE_AGY_MODE", "ok");
            using (var client_ = new AntigravityQuotaClient(selfExe_, 5000))
            {
                QuotaSnapshot live_ = client_.ReadQuotaAsync().GetAwaiter().GetResult();
                Check(live_.Weekly != null && Math.Abs(live_.Weekly.RemainingPercent - 75.0) < 0.001, "Fake CLI ok returns 75%.");
            }

            Environment.SetEnvironmentVariable("FAKE_AGY_MODE", "fail");
            bool failed_ = false;
            using (var client_ = new AntigravityQuotaClient(selfExe_, 5000))
            {
                try { client_.ReadQuotaAsync().GetAwaiter().GetResult(); }
                catch (InvalidOperationException ex_) { failed_ = ex_.Message.IndexOf("sensitive", StringComparison.OrdinalIgnoreCase) < 0; }
            }
            Check(failed_, "Fake CLI failure does not leak stderr.");

            Environment.SetEnvironmentVariable("FAKE_AGY_MODE", "sleep");
            bool timedOut_ = false;
            using (var client_ = new AntigravityQuotaClient(selfExe_, 250))
            {
                try { client_.ReadQuotaAsync().GetAwaiter().GetResult(); }
                catch (TimeoutException) { timedOut_ = true; }
            }
            Check(timedOut_, "Fake CLI timeout handled.");

            Console.WriteLine("GeminiProviderTests passed: " + count + " checks.");
            return 0;
        }
        catch (Exception ex_)
        {
            Console.Error.WriteLine("GeminiProviderTests FAILED: " + ex_);
            return 1;
        }
    }
}
