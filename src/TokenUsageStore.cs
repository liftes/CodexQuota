using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexQuota
{
    public sealed class TokenTotals
    {
        public long Total { get; set; }
        public long Input { get; set; }
        public long Cached { get; set; }
        public long Output { get; set; }
        public long Reasoning { get; set; }
        public void Add(TokenTotals value) { Total += value.Total; Input += value.Input; Cached += value.Cached; Output += value.Output; Reasoning += value.Reasoning; }
        public TokenTotals Delta(TokenTotals older) { return new TokenTotals { Total = Total-older.Total, Input = Math.Max(0,Input-older.Input), Cached = Math.Max(0,Cached-older.Cached), Output = Math.Max(0,Output-older.Output), Reasoning = Math.Max(0,Reasoning-older.Reasoning) }; }
    }
    public sealed class TokenUsageSnapshot
    {
        public Dictionary<string,TokenTotals> Days = new Dictionary<string,TokenTotals>();
        public TimeZoneInfo Zone = TimeZoneInfo.Local;
        public DateTime DayAt(DateTimeOffset instant) { return TimeZoneInfo.ConvertTime(instant, Zone).Date; }
        public bool Available;
        public DateTimeOffset? LastCheckedAt;
        public bool LastCheckComplete;
        public DateTimeOffset? LastTodayCheckedAt;
        public bool TodayCheckComplete;
        public TokenTotals At(DateTime day) { TokenTotals result_; return Days.TryGetValue(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),out result_) ? result_ : null; }
        public string Sum(DateTime today,int days) { long sum_=0; int found_=0; for(int i_=0;i_<days;i_++){ var t_=At(today.AddDays(-i_)); if(t_!=null){sum_+=t_.Total;found_++;} } return found_==0 ? "--" : Format(sum_); }
        public string TodaySum(DateTime today)
        {
            TokenTotals total_ = At(today);
            if (total_ != null) return Format(total_.Total);
            // A completed local scan does not prove that every session wrote a log.
            return "--";
        }
        public static string Format(long value) { return value>=1000000000 ? (value/1000000000.0).ToString("0.##",CultureInfo.InvariantCulture)+"B" : value>=1000000 ? (value/1000000.0).ToString("0.##",CultureInfo.InvariantCulture)+"M" : value>=1000 ? (value/1000.0).ToString("0.#",CultureInfo.InvariantCulture)+"k" : value.ToString(CultureInfo.InvariantCulture); }
    }
    public sealed class TokenUsageStore
    {
        public sealed class Cursor
        {
            public long Offset {get;set;} public long Length {get;set;} public long Created {get;set;} public long Modified {get;set;}
            public TokenTotals Last {get;set;} public Dictionary<string,TokenTotals> Days {get;set;}
            public Cursor(){ Days=new Dictionary<string,TokenTotals>(); }
        }
        private readonly string root, cache;
        private readonly TimeZoneInfo zone;
        private DateTime DayAt(DateTimeOffset instant) { return TimeZoneInfo.ConvertTime(instant, zone).Date; }
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit=64 };
        public const int RetentionDays = 90;
        public sealed class CacheState
        {
            public int Version { get; set; }
            public string ZoneId { get; set; }
            public string LastCheckedDay { get; set; }
            public string LastMaintenanceDay { get; set; }
            public long LastCheckedUtcTicks { get; set; }
            public bool LastCheckComplete { get; set; }
            public long LastTodayCheckedUtcTicks { get; set; }
            public bool TodayCheckComplete { get; set; }
            public Dictionary<string,Cursor> Index { get; set; }
            public CacheState() { Version = 1; Index = new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase); }
        }
        private CacheState state;
        public TokenUsageStore(string root,string cache,TimeZoneInfo zone=null){this.root=root;this.cache=cache;this.zone=zone??TimeZoneInfo.Local;}
        public static TokenUsageStore ForCurrentUser(string cacheRoot, TimeZoneInfo zone) { string home_=Environment.GetEnvironmentVariable("CODEX_HOME"); if(String.IsNullOrWhiteSpace(home_)) home_=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"); return new TokenUsageStore(home_,Path.Combine(cacheRoot,"Usage","DailyUsage.json"),zone); }
        private static IDictionary<string,object> Map(object v){return v as IDictionary<string,object>;}
        private static object Read(IDictionary<string,object> d,string k){object v_;return d!=null && d.TryGetValue(k,out v_) ? v_:null;}
        private static long Number(IDictionary<string,object> d,string k){try{return Math.Max(0,Convert.ToInt64(Read(d,k),CultureInfo.InvariantCulture));}catch{return 0;}}
        private static TokenTotals Totals(IDictionary<string,object> d){return new TokenTotals {Total=Number(d,"total_tokens"),Input=Number(d,"input_tokens"),Cached=Number(d,"cached_input_tokens"),Output=Number(d,"output_tokens"),Reasoning=Number(d,"reasoning_output_tokens")};}
        private void ParseLine(Cursor cursor,string line,DateTime cutoff)
        {
            if(line.IndexOf("token_count",StringComparison.Ordinal)<0)return;
            try {
                var e_=Map(serializer.DeserializeObject(line)); var p_=Map(Read(e_,"payload"));
                if(!Object.Equals(Read(e_,"type"),"event_msg") || !Object.Equals(Read(p_,"type"),"token_count"))return;
                var info_=Map(Read(p_,"info")); var total_=Map(Read(info_,"total_token_usage")); var last_=Map(Read(info_,"last_token_usage"));
                if(total_==null || Read(total_,"total_tokens")==null)return;
                DateTimeOffset time_; if(!DateTimeOffset.TryParse(Convert.ToString(Read(e_,"timestamp"),CultureInfo.InvariantCulture),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out time_))return;
                var current_=Totals(total_); TokenTotals delta_=cursor.Last==null || current_.Total<cursor.Last.Total ? (last_!=null?Totals(last_):current_) : current_.Delta(cursor.Last);
                cursor.Last=current_; if(delta_.Total<0 || (delta_.Total==0 && current_.Total!=0) || DayAt(time_)<cutoff)return;
                string key_=DayAt(time_).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); TokenTotals day_; if(!cursor.Days.TryGetValue(key_,out day_))cursor.Days[key_]=day_=new TokenTotals(); day_.Add(delta_);
            } catch (ArgumentException) {} catch (InvalidOperationException) {} catch (OverflowException) {}
        }
        // Filter before UTF-8 decoding: most rollout lines contain no counters.
        private static readonly byte[] tokenMarker = Encoding.ASCII.GetBytes("token_count");
        private static bool HasTokenMarker(byte[] bytes, int length)
        {
            int end_ = length - tokenMarker.Length;
            for (int i_ = 0; i_ <= end_; i_++)
            {
                if (bytes[i_] != tokenMarker[0]) continue;
                int j_ = 1;
                while (j_ < tokenMarker.Length && bytes[i_ + j_] == tokenMarker[j_]) j_++;
                if (j_ == tokenMarker.Length) return true;
            }
            return false;
        }
        // Byte offsets only advance past complete lines; never cache conversation content.
        private void ReadFile(FileInfo file,Cursor cursor,DateTime cutoff)
        {
            using(var stream_=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var line_=new MemoryStream()) {
                stream_.Position=cursor.Offset; long pos_=cursor.Offset; bool skip_=false; byte[] buffer_=new byte[65536]; int count_;
                long end_=Math.Min(stream_.Length,file.Length);
                while(pos_<end_ && (count_=stream_.Read(buffer_,0,(int)Math.Min(buffer_.Length,end_-pos_)))>0) {
                    for(int i_=0;i_<count_;i_++){byte b_=buffer_[i_];pos_++;if(b_==10){if(!skip_ && HasTokenMarker(line_.GetBuffer(),(int)line_.Length))ParseLine(cursor,Encoding.UTF8.GetString(line_.GetBuffer(),0,(int)line_.Length),cutoff);line_.SetLength(0);skip_=false;cursor.Offset=pos_;} else if(!skip_){if(line_.Length<2097152)line_.WriteByte(b_);else{line_.SetLength(0);skip_=true;}}}
                }
            }
        }
        private void LoadCache()
        {
            if (state != null) return;
            try
            {
                string json_ = File.ReadAllText(cache);
                var document_ = Map(serializer.DeserializeObject(json_));
                if (document_ == null) throw new InvalidDataException("Invalid usage cache.");
                if (document_.ContainsKey("Version"))
                {
                    state = serializer.Deserialize<CacheState>(json_);
                    if (state == null || state.Version != 1 || state.Index == null) throw new InvalidDataException("Invalid usage cache version.");
                }
                else
                {
                    // Migrate the original v0.9.1 per-session dictionary in place.
                    state = new CacheState { Index = serializer.Deserialize<Dictionary<string,Cursor>>(json_) };
                }
                if (state.Index == null) throw new InvalidDataException("Missing usage index.");
                state.Index = new Dictionary<string,Cursor>(state.Index, StringComparer.OrdinalIgnoreCase);
                foreach (string key_ in state.Index.Keys.ToArray())
                    if (state.Index[key_] == null || state.Index[key_].Days == null) state.Index.Remove(key_);
            }
            catch (IOException) { state = new CacheState(); }
            catch (UnauthorizedAccessException) { state = new CacheState(); }
            catch (ArgumentException) { state = new CacheState(); }
            catch (InvalidOperationException) { state = new CacheState(); }
        }

        private void SaveCache()
        {
            string temporary_ = cache + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                File.WriteAllText(temporary_, serializer.Serialize(state), new UTF8Encoding(false));
                if (File.Exists(cache)) File.Replace(temporary_, cache, null);
                else File.Move(temporary_, cache);
            }
            finally { RemoveTemporaryFile(); }
        }

        private void RemoveTemporaryFile()
        {
            try { File.Delete(cache + ".tmp"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Called on startup and at most once per local day. Persist the attempt
        // with the counters so restarting the app cannot trigger another scan.
        // A disabled Token feature may still prune its existing private cache.
        public TokenUsageSnapshot Maintain(DateTimeOffset now, bool reconcile, bool refreshToday = false, int minimumTodayIntervalSeconds = 60)
        {
            LoadCache();
            // Legacy caches used the Windows local calendar. Never mix daily buckets across zones.
            if ((state.ZoneId ?? TimeZoneInfo.Local.Id) != zone.Id) state = new CacheState();
            state.ZoneId = zone.Id;
            DateTime today_ = DayAt(now);
            string dayKey_ = today_.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            DateTime cutoff_ = today_.AddDays(1 - RetentionDays);
            string cutoffKey_ = cutoff_.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            bool maintenanceDue_ = state.LastMaintenanceDay != dayKey_;
            bool reconciliationDue_ = reconcile && state.LastCheckedDay != dayKey_;
            bool todayDue_ = reconcile && refreshToday && !reconciliationDue_ &&
                (state.LastTodayCheckedUtcTicks <= 0 || now.UtcDateTime.Ticks - state.LastTodayCheckedUtcTicks >= TimeSpan.FromSeconds(Math.Max(15, minimumTodayIntervalSeconds)).Ticks);
            if (maintenanceDue_) RemoveTemporaryFile();
            if (reconciliationDue_)
            {
                state.LastCheckComplete = Reconcile(cutoff_);
                state.TodayCheckComplete = state.LastCheckComplete;
                state.LastTodayCheckedUtcTicks = now.UtcDateTime.Ticks;
                state.LastCheckedDay = dayKey_;
                state.LastCheckedUtcTicks = now.UtcDateTime.Ticks;
            }
            if (todayDue_)
            {
                // A synchronized file can have event timestamps newer than its modification date.
                // Enumerate metadata and read only new or changed recent files.
                state.TodayCheckComplete = Reconcile(cutoff_);
                state.LastTodayCheckedUtcTicks = now.UtcDateTime.Ticks;
            }
            bool dirty_ = false;
            var snapshot_ = new TokenUsageSnapshot { Zone = zone, Available = state.Index.Count > 0 || state.LastCheckComplete, LastCheckComplete = state.LastCheckComplete, TodayCheckComplete = state.TodayCheckComplete };
            if (state.LastCheckedUtcTicks > 0 && state.LastCheckedUtcTicks <= DateTime.MaxValue.Ticks)
                snapshot_.LastCheckedAt = new DateTimeOffset(state.LastCheckedUtcTicks, TimeSpan.Zero);
            if (state.LastTodayCheckedUtcTicks > 0 && state.LastTodayCheckedUtcTicks <= DateTime.MaxValue.Ticks)
                snapshot_.LastTodayCheckedAt = new DateTimeOffset(state.LastTodayCheckedUtcTicks, TimeSpan.Zero);
            foreach (var entry_ in state.Index.ToArray())
            {
                Cursor cursor_ = entry_.Value;
                foreach (string key_ in cursor_.Days.Keys.ToArray())
                {
                    DateTime date_;
                    if (!DateTime.TryParseExact(key_, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date_) || String.CompareOrdinal(key_, cutoffKey_) < 0)
                    { cursor_.Days.Remove(key_); dirty_ = true; continue; }
                    TokenTotals value_ = cursor_.Days[key_];
                    if (value_ == null) { cursor_.Days.Remove(key_); dirty_ = true; continue; }
                    TokenTotals total_;
                    if (!snapshot_.Days.TryGetValue(key_, out total_)) snapshot_.Days[key_] = total_ = new TokenTotals();
                    total_.Add(value_);
                }
                // Keep a recent session's cursor even when it has no token data.
                // Old cursor records no longer contribute to the retained history.
                if (cursor_.Days.Count == 0 && (cursor_.Created <= 0 || cursor_.Created > DateTime.MaxValue.Ticks || DayAt(new DateTimeOffset(cursor_.Created, TimeSpan.Zero)) < cutoff_) && (cursor_.Modified <= 0 || cursor_.Modified > DateTime.MaxValue.Ticks || DayAt(new DateTimeOffset(cursor_.Modified, TimeSpan.Zero)) < cutoff_))
                { state.Index.Remove(entry_.Key); dirty_ = true; }
            }
            if (maintenanceDue_) state.LastMaintenanceDay = dayKey_;
            if (reconciliationDue_ || todayDue_ || dirty_ || (maintenanceDue_ && File.Exists(cache)))
            {
                try { SaveCache(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return snapshot_;
        }

        private bool Reconcile(DateTime cutoff)
        {
            var visited_ = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool available_ = false, complete_ = true;
            foreach (string folder_ in new[] { "sessions", "archived_sessions" })
            {
                string path_ = Path.Combine(root, folder_);
                if (!Directory.Exists(path_)) continue;
                available_ = true;
                try
                {
                    foreach (string name_ in Directory.EnumerateFiles(path_, "rollout-*.jsonl", SearchOption.AllDirectories))
                    {
                        try
                        {
                            var file_ = new FileInfo(name_);
                            if (DayAt(file_.LastWriteTimeUtc) < cutoff && DayAt(file_.CreationTimeUtc) < cutoff && !state.Index.ContainsKey(file_.Name)) continue;
                            string id_ = file_.Name;
                            if (!visited_.Add(id_)) continue;
                            Cursor cursor_;
                            if (!state.Index.TryGetValue(id_, out cursor_) || cursor_.Offset > file_.Length || (cursor_.Created != file_.CreationTimeUtc.Ticks && cursor_.Modified != file_.LastWriteTimeUtc.Ticks) || (cursor_.Length != 0 && cursor_.Length >= file_.Length && cursor_.Modified != file_.LastWriteTimeUtc.Ticks))
                            {
                                cursor_ = new Cursor { Created = file_.CreationTimeUtc.Ticks };
                                state.Index[id_] = cursor_;
                            }
                            if (cursor_.Offset < file_.Length && (cursor_.Modified != file_.LastWriteTimeUtc.Ticks || cursor_.Length != file_.Length || cursor_.Offset == 0))
                                ReadFile(file_, cursor_, cutoff);
                            // Empty logs also need a modification time for later pruning.
                            cursor_.Modified = file_.LastWriteTimeUtc.Ticks;
                            cursor_.Length = file_.Length;
                        }
                        catch (IOException) { complete_ = false; }
                        catch (UnauthorizedAccessException) { complete_ = false; }
                    }
                }
                catch (IOException) { complete_ = false; }
                catch (UnauthorizedAccessException) { complete_ = false; }
            }
            return available_ && complete_;
        }
    }
}
