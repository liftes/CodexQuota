using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using CodexQuota;
internal static class TokenUsageTests
{
    private static int count;
    private static void Check(bool ok, string message) { count++; if (!ok) throw new Exception(message); }
    private static string Line(DateTime date, long total, long last)
    {
        return "{\"timestamp\":\"" + new DateTimeOffset(date).ToString("o") + "\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":"+total+",\"input_tokens\":"+total+"},\"last_token_usage\":{\"total_tokens\":"+last+",\"input_tokens\":"+last+"}}}}";
    }
    private static DateTimeOffset At(DateTime day) { return new DateTimeOffset(day.AddHours(12)); }
    public static int Main()
    {
        string root_ = Path.Combine(Path.GetTempPath(), "CodexQuota-test-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root_, "sessions"));
        string file_ = Path.Combine(root_, "sessions", "rollout-test.jsonl"), cache_ = Path.Combine(root_, "cache", "usage.json");
        DateTime day_ = DateTime.Today;
        try
        {
            File.WriteAllText(file_, Line(day_.AddDays(-90), 25, 25)+"\n"+Line(day_.AddDays(-89), 55, 30)+"\n"+Line(day_.AddDays(-1),155,100)+"\n"+Line(day_.AddDays(-1),155,100)+"\n"+Line(day_,225,70)+"\n");
            var store_ = new TokenUsageStore(root_, cache_);
            var s_ = store_.Maintain(At(day_), true);
            Check(s_.At(day_.AddDays(-1)).Total==100 && s_.At(day_).Total==70, "Cumulative events and duplicate totals, midnight split");
            Check(s_.Sum(day_,3)=="170", "Rolling sum");
            Check(s_.At(day_.AddDays(-90))==null && s_.At(day_.AddDays(-89)).Total==30, "Exact 90-day retention boundary");
            Check(s_.LastCheckedAt==At(day_) && s_.LastCheckComplete, "Reconciliation timestamp and result");
            File.AppendAllText(file_, Line(day_,265,40));
            Check(store_.Maintain(At(day_), true).At(day_).Total==70, "Same-day checks do not scan again");
            Check(new TokenUsageStore(root_,cache_).Maintain(At(day_),true).At(day_).Total==70, "Restart respects persisted daily check");
            Check(store_.Maintain(At(day_.AddDays(1)),true).At(day_).Total==70, "Incomplete line not counted");
            File.AppendAllText(file_,"\n");
            Check(store_.Maintain(At(day_.AddDays(2)),true).At(day_).Total==110, "Completed line counted once on next check");
            Check(new TokenUsageStore(root_,cache_).Maintain(At(day_.AddDays(2)),true).At(day_).Total==110, "Restart restores cursor and days");
            Directory.CreateDirectory(Path.Combine(root_,"archived_sessions"));
            string archived_ = Path.Combine(root_,"archived_sessions",Path.GetFileName(file_));
            File.Move(file_, archived_);
            Check(store_.Maintain(At(day_.AddDays(3)),true).At(day_).Total==110, "Archive move does not double count");
            Check(s_.At(day_.AddDays(-2))==null, "Unknown day remains unknown");
            File.AppendAllText(archived_,Line(day_.AddDays(4),300,35)+"\n");
            File.WriteAllText(cache_+".tmp","interrupted save");
            var disabled_ = store_.Maintain(At(day_.AddDays(4)),false);
            Check(!File.Exists(cache_+".tmp") && disabled_.At(day_.AddDays(4))==null, "Disabled feature prunes temporary cache without scanning logs");
            Check(store_.Maintain(At(day_.AddDays(4)),true).At(day_.AddDays(4)).Total==35,"Enabling after maintenance scans once");
            File.Delete(archived_);
            var retained_ = store_.Maintain(At(day_.AddDays(5)),true);
            Check(retained_.At(day_).Total==110,"Deleted source does not erase retained history");
            var expired_ = new TokenUsageStore(root_,cache_).Maintain(At(day_.AddDays(94)),false);
            Check(expired_.Days.Count==0,"Expired history cleared even while disabled");
            var serializer_ = new JavaScriptSerializer();
            var state_ = serializer_.Deserialize<TokenUsageStore.CacheState>(File.ReadAllText(cache_));
            Check(state_.Index.Count==0 && state_.LastMaintenanceDay==day_.AddDays(94).ToString("yyyy-MM-dd"),"Expired cursors removed from persisted cache");
            // Simulate a daily scan before any usage and an incremental refresh later on the same day.
            string todayRoot_=Path.Combine(root_,"today-root");Directory.CreateDirectory(Path.Combine(todayRoot_,"sessions"));
            string todayCache_=Path.Combine(root_,"today-cache","usage.json");
            var todayStore_=new TokenUsageStore(todayRoot_,todayCache_);
            var empty_=todayStore_.Maintain(At(day_),true);
            Check(empty_.TodaySum(day_)=="--","A local scan without a today record must not claim zero.");
            string todayLog_=Path.Combine(todayRoot_,"sessions","rollout-today.jsonl");
            File.WriteAllText(todayLog_,Line(day_,128400,128400)+"\n");
            Check(todayStore_.Maintain(At(day_).AddSeconds(20),true,true,60).TodaySum(day_)=="--","Today refresh observes interval.");
            File.SetLastWriteTime(todayLog_,day_.AddDays(-1).AddHours(22));
            var updated_=new TokenUsageStore(todayRoot_,todayCache_).Maintain(At(day_).AddMinutes(2),true,true,60);
            Check(updated_.TodaySum(day_)=="128.4k" && updated_.LastCheckedAt==At(day_) && updated_.LastTodayCheckedAt==At(day_).AddMinutes(2),"Today incremental scan includes synchronized logs with a previous-day modification time.");
            File.AppendAllText(todayLog_,Line(day_,256800,128400)+"\n");
            Check(todayStore_.Maintain(At(day_).AddMinutes(3),true,true,60).TodaySum(day_)=="256.8k","Today additions use cumulative deltas.");
            File.WriteAllText(Path.Combine(todayRoot_,"sessions","rollout-explicit-zero.jsonl"),Line(day_.AddDays(1),0,0)+"\n");
            Check(todayStore_.Maintain(At(day_.AddDays(1)),true).TodaySum(day_.AddDays(1))=="0","An explicit zero record remains a known zero.");
            Check(TokenUsageSnapshot.Format(1603270000L)=="1.6B" && TokenUsageSnapshot.Format(90000000)=="90M","Billions use B and millions retain M.");
            Check(new TokenUsageSnapshot().TodaySum(day_)=="--","Unknown today is not fabricated as zero.");
            string splitRoot_ = Path.Combine(root_, "midnight");
            Directory.CreateDirectory(Path.Combine(splitRoot_, "sessions"));
            string splitFile_ = Path.Combine(splitRoot_, "sessions", "rollout-long.jsonl");
            File.WriteAllText(splitFile_, Line(day_.AddSeconds(-1).ToUniversalTime(), 10000, 10000)+"\n");
            var splitStore_ = new TokenUsageStore(splitRoot_, Path.Combine(root_, "split", "usage.json"));
            splitStore_.Maintain(new DateTimeOffset(day_.AddSeconds(-1)), true);
            File.AppendAllText(splitFile_, Line(day_.ToUniversalTime(), 10040, 40)+"\n");
            File.SetLastWriteTime(splitFile_, day_.AddSeconds(-1));
            var split_ = splitStore_.Maintain(new DateTimeOffset(day_), true);
            Check(split_.TodaySum(day_)=="40" && split_.At(day_.AddDays(-1)).Total==10000, "Local midnight counts only the new UTC event delta despite stale file time.");
            string zoneRoot_ = Path.Combine(root_, "zones");
            Directory.CreateDirectory(Path.Combine(zoneRoot_, "sessions"));
            string zoneFile_ = Path.Combine(zoneRoot_, "sessions", "rollout-zone.jsonl");
            string zoneCache_ = Path.Combine(zoneRoot_, "usage.json");
            DateTime utc_ = DateTime.UtcNow.Date.AddDays(-1).AddHours(16);
            File.WriteAllText(zoneFile_, Line(utc_.AddSeconds(-1),100,100)+"\n"+Line(utc_,140,40)+"\n");
            var china_ = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
            var chinaUsage_ = new TokenUsageStore(zoneRoot_,zoneCache_,china_).Maintain(utc_,true);
            Check(chinaUsage_.TodaySum(chinaUsage_.DayAt(utc_))=="40" && chinaUsage_.Sum(chinaUsage_.DayAt(utc_),3)=="140","UTC 16:00 starts a new day in China.");
            var utcUsage_ = new TokenUsageStore(zoneRoot_,zoneCache_,TimeZoneInfo.Utc).Maintain(utc_,true);
            Check(utcUsage_.TodaySum(utcUsage_.DayAt(utc_))=="140","Switching to UTC rebuilds cached days.");
            var west_ = new TokenUsageStore(zoneRoot_,zoneCache_,TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time")).Maintain(utc_,true);
            Check(west_.TodaySum(west_.DayAt(utc_))=="140" && west_.DayAt(new DateTimeOffset(2026,7,1,7,0,0,TimeSpan.Zero)).Day==1 && west_.DayAt(new DateTimeOffset(2026,1,1,7,0,0,TimeSpan.Zero)).Day==31,"Pacific midnight follows daylight saving.");
            string legacy_ = Path.Combine(root_,"cache","legacy.json");
            var oldIndex_ = new Dictionary<string,TokenUsageStore.Cursor>();
            var oldCursor_ = new TokenUsageStore.Cursor { Modified = At(day_).UtcDateTime.Ticks };
            oldCursor_.Days[day_.ToString("yyyy-MM-dd")] = new TokenTotals { Total=123 };
            oldIndex_["rollout-old.jsonl"] = oldCursor_;
            File.WriteAllText(legacy_,serializer_.Serialize(oldIndex_));
            Check(new TokenUsageStore(root_,legacy_).Maintain(At(day_),false).At(day_).Total==123,"Legacy cache migrates without losing retained records");
            Check(serializer_.Deserialize<TokenUsageStore.CacheState>(File.ReadAllText(legacy_)).Version==1,"Migration writes versioned cache");
            string second_ = Path.Combine(root_,"device-b","Usage","DailyUsage.json");
            Check(new TokenUsageStore(root_,second_).Maintain(At(day_),false).Days.Count==0 && !File.Exists(second_),"Separate device cache cannot inherit another device's statistics");
            File.WriteAllText(legacy_,"invalid cache");
            Check(new TokenUsageStore(root_,legacy_).Maintain(At(day_),true).Days.Count==0,"Damaged cache recovers safely");
            Console.WriteLine("PASS: "+count+" token cache checks."); return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { Directory.Delete(root_,true); }
    }
}
