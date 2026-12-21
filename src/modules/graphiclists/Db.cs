using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;

namespace CliAnything.WinCC.Modules.GraphicLists
{
    /// <summary>One ResourceListData row with its picture path per project language.</summary>
    public sealed class ListEntry
    {
        public int DataId, TextId;
        public double From, To;
        public bool IsDefault;
        public Dictionary<int, string> Paths = new Dictionary<int, string>();
    }

    /// <summary>Read-only SELECTs on the project configuration database. All writes go through ASO.</summary>
    public sealed class ProjectDb : IDisposable
    {
        readonly SqlConnection cn;
        public readonly List<int> Languages = new List<int>();

        public ProjectDb(ImportConfig cfg)
        {
            var b = new SqlConnectionStringBuilder();
            b.DataSource = cfg.SqlInstance;
            b.InitialCatalog = cfg.Dsn;
            b.IntegratedSecurity = true;
            b.ConnectTimeout = 5;
            cn = new SqlConnection(b.ConnectionString);
            cn.Open();
            foreach (object[] r in Query("SELECT LANGUAGEID FROM TXTLanguages ORDER BY LANGUAGEORDER"))
                Languages.Add(Int(r[0]));
            if (Languages.Count == 0) throw new InvalidOperationException("project has no text library languages");
        }

        public void Dispose() { cn.Dispose(); }

        List<object[]> Query(string sql, params object[] args)
        {
            var rows = new List<object[]>();
            using (var cmd = cn.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@p" + i, args[i]);
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) { var row = new object[r.FieldCount]; r.GetValues(row); rows.Add(row); }
            }
            return rows;
        }

        object Scalar(string sql, params object[] args)
        {
            var rows = Query(sql, args);
            return rows.Count == 0 || rows[0][0] is DBNull ? null : rows[0][0];
        }

        static int Int(object v) { return v == null || v is DBNull ? 0 : Convert.ToInt32(v); }
        static double Dbl(object v) { return v == null || v is DBNull ? double.NaN : Convert.ToDouble(v); }

        /// <summary>RLISTID of the graphic/text list with this name, or null.</summary>
        public int? FindList(string name)
        {
            object v = Scalar("SELECT RLISTID FROM ResourceList WHERE RLISTNAME = @p0", name);
            return v == null ? (int?)null : Int(v);
        }

        /// <summary>{ DATATYPE, RESOURCETYPE } of a list, or null.</summary>
        public int[] ListTypes(int listId)
        {
            var rows = Query("SELECT DATATYPE, RESOURCETYPE FROM ResourceList WHERE RLISTID = @p0", listId);
            return rows.Count == 0 ? null : new[] { Int(rows[0][0]), Int(rows[0][1]) };
        }

        public int NextListId()
        {
            return Int(Scalar("SELECT ISNULL(MAX(RLISTID), 0) + 1 FROM ResourceList"));
        }

        public int NextListDataId()
        {
            return Int(Scalar("SELECT ISNULL(MAX(RLISTDATAID), 0) + 1 FROM ResourceListData"));
        }

        /// <summary>Existing TEXTID whose text equals this path in every project language, or null.</summary>
        public int? FindText(string text)
        {
            string where = string.Join(" AND ", Languages.Select(l => "L" + l + " = @p0"));
            object v = Scalar("SELECT TOP 1 TEXTID FROM TXTTable WHERE " + where + " ORDER BY TEXTID", text);
            return v == null ? (int?)null : Int(v);
        }

        /// <summary>All value ranges of a list with their picture paths, ordered by RANGE_FROM.</summary>
        public List<ListEntry> Entries(int listId)
        {
            string cols = string.Join(", ", Languages.Select(l => "t.L" + l));
            string sql = "SELECT d.RLISTDATAID, d.RANGE_FROM, d.RANGE_TO, d.RANGE_DEFAULT, d.TEXTID, " + cols +
                         " FROM ResourceListData d LEFT JOIN TXTTable t ON t.TEXTID = d.TEXTID" +
                         " WHERE d.RLISTID = @p0 ORDER BY d.RANGE_FROM";
            var list = new List<ListEntry>();
            foreach (object[] r in Query(sql, listId))
            {
                var e = new ListEntry();
                e.DataId = Int(r[0]);
                e.From = Dbl(r[1]);
                e.To = Dbl(r[2]);
                e.IsDefault = Int(r[3]) != 0;
                e.TextId = Int(r[4]);
                for (int i = 0; i < Languages.Count; i++)
                    e.Paths[Languages[i]] = r[5 + i] is DBNull ? null : Convert.ToString(r[5 + i]).TrimEnd();
                list.Add(e);
            }
            return list;
        }
    }
}
