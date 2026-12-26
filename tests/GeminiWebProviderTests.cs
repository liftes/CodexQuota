using System;
using System.Threading;
using CodexQuota;

internal static class GeminiWebProviderTests
{
    private static int count;

    private static void Check(bool condition, string message)
    {
        count++;
        if (!condition) throw new Exception(message);
    }

    private static void Reject(string json, Type expected, string message)
    {
        try { GeminiWebQuotaParser.Parse(json); }
        catch (Exception ex_)
        {
            if (expected.IsInstanceOfType(ex_)) { Check(true, message); return; }
            throw new Exception("Unexpected exception for " + message + ": " + ex_.GetType().Name);
        }
        throw new Exception("Accepted invalid data: " + message);
    }

    private static int RunFakeHelper(string mode)
    {
        if (mode == "ok")
        {
            Console.Write("{\"status\":\"ok\",\"currentUsed\":39,\"weeklyUsed\":3,\"currentResetAt\":1798179360000,\"weeklyResetAt\":1798294560000,\"plan\":\"PLUS\",\"timestamp\":1798160000000}");
            return 0;
        }
        if (mode == "login")
        {
            Console.Write("{\"status\":\"needs_login\"}");
            return 2;
        }
        if (mode == "sleep")
        {
            Thread.Sleep(5000);
            return 0;
        }
        Console.Write("{\"status\":\"error\",\"message\":\"boom\"}");
        return 1;
    }

    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--fetch")
            return RunFakeHelper(Environment.GetEnvironmentVariable("FAKE_GEMINI_WEB_MODE") ?? "ok");

        try
        {
            string okJson_ = "{\"status\":\"ok\",\"currentUsed\":39,\"weeklyUsed\":3,\"currentResetAt\":1798179360000,\"weeklyResetAt\":1798294560000,\"account\":\"user@example.com\",\"plan\":\"PLUS\",\"timestamp\":1798160000000}";
            QuotaSnapshot parsed_ = GeminiWebQuotaParser.Parse(okJson_);
            Check(parsed_.ProviderId == "gemini", "ProviderId is gemini.");
            Check(parsed_.AccountLabel == "u***@example.com", "Account email masked.");
            Check(parsed_.PlanType == "PLUS", "Plan preserved.");
            Check(parsed_.FiveHour != null && Math.Abs(parsed_.FiveHour.UsedPercent - 39.0) < 0.001, "Current used percent parsed.");
            Check(parsed_.FiveHour != null && Math.Abs(parsed_.FiveHour.RemainingPercent - 61.0) < 0.001, "Current remaining percent computed.");
            Check(parsed_.Weekly != null && Math.Abs(parsed_.Weekly.UsedPercent - 3.0) < 0.001, "Weekly used percent parsed.");
            Check(parsed_.Weekly != null && parsed_.Weekly.ResetsAt.HasValue, "Weekly reset time parsed.");

            string weeklyOnly_ = "{\"status\":\"ok\",\"currentUsed\":null,\"weeklyUsed\":12.5}";
            QuotaSnapshot weeklyOnlyParsed_ = GeminiWebQuotaParser.Parse(weeklyOnly_);
            Check(weeklyOnlyParsed_.FiveHour == null && weeklyOnlyParsed_.Weekly != null, "Null currentUsed leaves FiveHour null.");

            string textResetJson_ = "{\"status\":\"ok\",\"currentUsed\":88,\"weeklyUsed\":6,\"currentResetText\":\"15:16\",\"weeklyResetText\":\"12\u670826\u65e523:16\",\"timestamp\":1798177571928}";
            QuotaSnapshot textResetParsed_ = GeminiWebQuotaParser.Parse(textResetJson_);
            Check(textResetParsed_.FiveHour != null && textResetParsed_.FiveHour.ResetsAt.HasValue, "currentResetText parsed into FiveHour.ResetsAt.");
            Check(textResetParsed_.Weekly != null && textResetParsed_.Weekly.ResetsAt.HasValue, "weeklyResetText parsed into Weekly.ResetsAt.");

            Reject("", typeof(FormatException), "Empty JSON rejected.");
            Reject("{\"status\":\"needs_login\"}", typeof(GeminiLoginRequiredException), "needs_login throws GeminiLoginRequiredException.");
            Reject("{\"status\":\"error\",\"message\":\"failed\"}", typeof(InvalidOperationException), "error status throws InvalidOperationException.");
            Reject("{\"status\":\"ok\",\"currentUsed\":101}", typeof(FormatException), "Percent > 100 rejected.");
            Reject("{\"status\":\"ok\",\"weeklyUsed\":-1}", typeof(FormatException), "Percent < 0 rejected.");
            Reject("{\"status\":\"ok\"}", typeof(FormatException), "Missing both windows rejected.");

            string selfExe_ = typeof(GeminiWebProviderTests).Assembly.Location;
            Environment.SetEnvironmentVariable("FAKE_GEMINI_WEB_MODE", "ok");
            using (var client_ = new GeminiWebQuotaClient(selfExe_, 5000))
            {
                QuotaSnapshot live_ = client_.ReadQuotaAsync().GetAwaiter().GetResult();
                Check(live_.FiveHour != null && Math.Abs(live_.FiveHour.RemainingPercent - 61.0) < 0.001, "Fake helper ok returns 61% remaining.");
            }

            Environment.SetEnvironmentVariable("FAKE_GEMINI_WEB_MODE", "login");
            bool needsLogin_ = false;
            using (var client_ = new GeminiWebQuotaClient(selfExe_, 5000))
            {
                try { client_.ReadQuotaAsync().GetAwaiter().GetResult(); }
                catch (GeminiLoginRequiredException) { needsLogin_ = true; }
            }
            Check(needsLogin_, "Fake helper login surfaces GeminiLoginRequiredException.");

            Environment.SetEnvironmentVariable("FAKE_GEMINI_WEB_MODE", "sleep");
            bool timedOut_ = false;
            using (var client_ = new GeminiWebQuotaClient(selfExe_, 250))
            {
                try { client_.ReadQuotaAsync().GetAwaiter().GetResult(); }
                catch (TimeoutException) { timedOut_ = true; }
            }
            Check(timedOut_, "Fake helper timeout handled.");

            Console.WriteLine("GeminiWebProviderTests passed: " + count + " checks.");
            return 0;
        }
        catch (Exception ex_)
        {
            Console.Error.WriteLine("GeminiWebProviderTests FAILED: " + ex_);
            return 1;
        }
    }
}
