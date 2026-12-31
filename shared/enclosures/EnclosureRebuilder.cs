using System;
using System.Collections.Generic;
using System.IO;

namespace Uohd.Enclosures
{
    public interface IEnclosureSource
    {
        int Width { get; }
        int Height { get; }
        ColumnInput Read(int x, int y);
    }

    /// <summary>
    /// Main-loop cooperative rebuild of one map. Each edit is a job of its own: only edits that overlap, or
    /// reach the same known room (baked or rebuilt), share one, and a job publishes its region whole, after
    /// all its columns and links exist. This schedules geometry and computes none, so it is not part of the
    /// baked archives' source stamp (install.py).
    /// </summary>
    public sealed class EnclosureRebuilder
    {
        private sealed class Part
        {
            public readonly ChunkKey Key;
            public int Cursor; // cells read
            public readonly List<EnclosureColumn> Columns = new List<EnclosureColumn>();
            public Part(ChunkKey key) { Key = key; }
        }
        private sealed class Job
        {
            public readonly List<Part> Parts = new List<Part>(); // by X, then Y
            public int Next; // every part before it is read
            public List<EnclosureColumn> Columns;
            public IEnumerator<int> Graph;
        }
        private readonly string _root;
        private readonly int _map;
        private RebuildIndex _index;
        private readonly IEnclosureSource _source;
        private readonly List<Job> _queue = new List<Job>(); // the first is being built
        private readonly Dictionary<ChunkKey, Job> _jobs = new Dictionary<ChunkKey, Job>(); // each queued chunk's
        private readonly Dictionary<ChunkKey, ChunkKey[]> _groups = new Dictionary<ChunkKey, ChunkKey[]>(); // each rebuilt chunk's table
        private uint _revision;
        public readonly Dictionary<ChunkKey, RoomTable> Tables = new Dictionary<ChunkKey, RoomTable>();
        public EnclosureRebuilder(string root, int map, IEnclosureSource source) { _root = root; _map = map; _source = source; }
        public bool Busy { get { return _queue.Count > 0; } }
        public void Invalidate(int x0, int y0, int x1, int y1)
        {
            // A chunk of margin: an edit changes its neighbours' columns and the rooms reaching over the border.
            var edited = new HashSet<ChunkKey>();
            for (int x = EnclosureConstants.ChunkOf(x0) - 1; x <= EnclosureConstants.ChunkOf(x1) + 1; x++)
            {
                for (int y = EnclosureConstants.ChunkOf(y0) - 1; y <= EnclosureConstants.ChunkOf(y1) + 1; y++)
                { if (x >= 0 && y >= 0 && x * 16 < _source.Width && y * 16 < _source.Height) { edited.Add(new ChunkKey(_map, x, y)); } }
            }
            if (edited.Count == 0) { return; }
            if (_index == null) { _index = new RebuildIndex(Path.Combine(_root, _map.ToString()), _map); }
            // Everything that must be replaced together: whole rooms, whole tables and the jobs they meet.
            var chunks = new HashSet<ChunkKey>(edited); var open = new Queue<ChunkKey>(edited); var met = new HashSet<Job>();
            while (open.Count > 0)
            {
                var k = open.Dequeue(); ChunkKey[] group; Job queued;
                foreach (var g in _index.Region(k)) { if (chunks.Add(g)) { open.Enqueue(g); } }
                if (_groups.TryGetValue(k, out group)) { foreach (var g in group) { if (chunks.Add(g)) { open.Enqueue(g); } } }
                if (_jobs.TryGetValue(k, out queued) && met.Add(queued)) { foreach (var p in queued.Parts) { if (chunks.Add(p.Key)) { open.Enqueue(p.Key); } } }
            }
            // The job keeps its earliest turn; one already being built goes last, so a place that keeps
            // changing cannot hold up the others. Columns the edit does not reach stay read.
            var building = _queue.Count > 0 ? _queue[0] : null; int turn = -1; var kept = new Dictionary<ChunkKey, Part>();
            for (int i = 0; i < _queue.Count;)
            {
                var old = _queue[i]; if (!met.Contains(old)) { i++; continue; }
                if (old != building && turn < 0) { turn = i; }
                if (old.Graph != null) { old.Graph.Dispose(); }
                foreach (var p in old.Parts) { if (!edited.Contains(p.Key)) { kept.Add(p.Key, p); } }
                _queue.RemoveAt(i);
            }
            var job = new Job();
            foreach (var k in chunks) { Part p; job.Parts.Add(kept.TryGetValue(k, out p) ? p : new Part(k)); _jobs[k] = job; }
            job.Parts.Sort((a, b) => a.Key.X != b.Key.X ? a.Key.X.CompareTo(b.Key.X) : a.Key.Y.CompareTo(b.Key.Y));
            _queue.Insert(turn < 0 ? _queue.Count : turn, job);
        }
        /// <summary>Read at most columnBudget columns, or link for about 2 ms. True when a region was published.</summary>
        public bool Step(int columnBudget)
        {
            if (columnBudget <= 0) { throw new ArgumentOutOfRangeException("columnBudget"); }
            if (_queue.Count == 0) { return false; }
            var job = _queue[0];
            while (job.Next < job.Parts.Count)
            {
                var part = job.Parts[job.Next];
                while (part.Cursor < 256)
                {
                    if (columnBudget-- == 0) { return false; }
                    int index = part.Cursor++, x = part.Key.X * 16 + index % 16, y = part.Key.Y * 16 + index / 16;
                    if (x < _source.Width && y < _source.Height) { part.Columns.Add(ColumnBuilder.Build(_source.Read(x, y))); }
                }
                job.Next++;
            }
            if (job.Graph == null)
            {
                job.Columns = new List<EnclosureColumn>(job.Parts.Count * 256);
                foreach (var p in job.Parts) { job.Columns.AddRange(p.Columns); }
                job.Graph = VolumeBuilder.CalculateSteps(_map, job.Columns, new EdgeBarrier[0]).GetEnumerator();
            }
            var watch = System.Diagnostics.Stopwatch.StartNew(); bool finished = false;
            do { if (!job.Graph.MoveNext()) { finished = true; break; } } while (watch.ElapsedMilliseconds < 2);
            if (!finished) { return false; }
            job.Graph.Dispose();
            if (_revision == uint.MaxValue) { throw new InvalidOperationException("Enclosure revisions exhausted; restart the session."); }
            _revision++;
            var completed = job.Parts.ConvertAll(p => p.Key).ToArray();
            var table = RoomTopology.Build(_map, completed[0].X * 16, completed[0].Y * 16, _revision, true, job.Columns);
            // A job holds whole tables, so this one replaces every table it touches, each named by its first chunk.
            foreach (var k in completed)
            {
                ChunkKey[] old;
                if (_groups.TryGetValue(k, out old)) { Tables.Remove(new ChunkKey(_map, old[0].X * 16, old[0].Y * 16)); }
                _groups[k] = completed; _jobs.Remove(k);
            }
            Tables[new ChunkKey(_map, table.X, table.Y)] = table;
            _queue.RemoveAt(0); return true;
        }
    }

    /// <summary>Gives each busy map a step in turn, so one map's edits cannot stop another's.</summary>
    public sealed class RebuildTurns
    {
        private readonly List<EnclosureRebuilder> _maps = new List<EnclosureRebuilder>();
        private int _next;
        public void Add(EnclosureRebuilder map) { _maps.Add(map); }
        public void Step(int columnBudget)
        {
            for (int i = 0; i < _maps.Count; i++)
            {
                var map = _maps[_next]; _next = (_next + 1) % _maps.Count;
                if (map.Busy) { map.Step(columnBudget); return; }
            }
        }
    }
}
