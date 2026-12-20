using System.Collections.Generic;
using Uohd.WorldModels;

namespace WorldPhysics.Tests
{
    // Copies share fixture data, but never a cursor. Either use Create() or populate
    // the source before copying it into separate column and footprint adapters.
    public struct InMemoryColumnSource : IColumnSource, IFootprintSource
    {
        private sealed class Data
        {
            public readonly Dictionary<long, TileColumn> Columns = new Dictionary<long, TileColumn>();
            public readonly Dictionary<long, List<Entry>> Items = new Dictionary<long, List<Entry>>();
            public readonly Dictionary<int, uint[]> Rows = new Dictionary<int, uint[]>();
            public readonly Dictionary<int, CompiledWorldModel> Models = new Dictionary<int, CompiledWorldModel>();
            public bool Loaded;
            public int Overhang;
        }

        private readonly struct Entry
        {
            public readonly TileItemSample Item;
            public readonly int Pass;

            public Entry(in TileItemSample item, int pass)
            {
                Item = item;
                Pass = pass;
            }
        }

        private Data _data;
        private Data Storage => _data ?? (_data = new Data());
        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;
        public static InMemoryColumnSource Create() => new InMemoryColumnSource { _data = new Data() };

        public bool ModelsLoaded
        {
            get { return _data != null && _data.Loaded; }
            set { Storage.Loaded = value; }
        }

        public int WalkOverhangTiles
        {
            get { return _data == null ? 0 : _data.Overhang; }
            set { Storage.Overhang = value; }
        }

        public void SetColumn(in TileColumn column) => Storage.Columns[Key(column.X, column.Y)] = column;
        public void SetRows(int graphic, uint[] rows) => Storage.Rows[graphic] = rows;

        public void SetModel(CompiledWorldModel model)
        {
            Storage.Models[model.Id] = model;
            ModelsLoaded = true;
            if (model.OverhangTiles > WalkOverhangTiles) { WalkOverhangTiles = model.OverhangTiles; }
        }

        public void Add(int x, int y, in TileItemSample item) => AddEntry(x, y, item, -1);
        public void Add(int x, int y, in TileItemSample item, ColumnPass pass) => AddEntry(x, y, item, (int)pass);

        private void AddEntry(int x, int y, in TileItemSample item, int pass)
        {
            long key = Key(x, y);
            if (!Storage.Columns.ContainsKey(key)) { SetColumn(new TileColumn(x, y)); }
            List<Entry> list;
            if (!_data.Items.TryGetValue(key, out list))
            {
                list = new List<Entry>();
                _data.Items.Add(key, list);
            }
            list.Add(new Entry(item, pass));
        }

        public bool TryGetColumn(int x, int y, out TileColumn column)
        {
            column = default(TileColumn);
            return _data != null && _data.Columns.TryGetValue(Key(x, y), out column) && column.IsAvailable;
        }

        public void Visit<TVisitor>(in TileColumn column, ColumnPass pass, ref TVisitor visitor)
            where TVisitor : struct, ITileVisitor
        {
            List<Entry> list;
            if (_data == null || !_data.Items.TryGetValue(Key(column.X, column.Y), out list)) { return; }
            foreach (Entry entry in list)
            {
                if ((entry.Pass == -1 || entry.Pass == (int)pass) && !visitor.Visit(entry.Item)) { return; }
            }
        }

        public bool TryGetModel(int graphic, out CompiledWorldModel model)
        {
            model = null;
            return ModelsLoaded && _data.Models.TryGetValue(graphic, out model);
        }

        public uint[] GetCollisionRows(int graphic)
        {
            uint[] rows;
            return _data != null && _data.Rows.TryGetValue(graphic, out rows) ? rows : null;
        }
    }
}
