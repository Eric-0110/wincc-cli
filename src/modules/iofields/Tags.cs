using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using CCDMASOLib;
using CCPROJECTMGRLib;

namespace CliAnything.WinCC.Modules.IoFields
{
    /// <summary>Internal tags through the DM ASO (writes) and the configuration database (read-only checks).</summary>
    public sealed class Tags : IDisposable
    {
        const int FloatType = 8, FloatBits = 32;   // "Floating point number 32-bit IEEE 754"
        // VARFLAGS bits (aplib\DMDEFS.H): Runtime applies STARTVALUE only with DM_HAS_STARTUP_VALUE ("Variable hat Initialisierungswert");
        // without it an internal tag starts at 0 with quality 0x4C (uncertain, initial value)
        const int InternalVar = 0x2, HasStartupValue = 0x40;
        readonly ImportConfig cfg;
        readonly SqlConnection cn;
        ICCDmAso dm;

        public Tags(ImportConfig cfg)
        {
            this.cfg = cfg;
            var b = new SqlConnectionStringBuilder { DataSource = cfg.SqlInstance, InitialCatalog = cfg.Dsn, IntegratedSecurity = true, ConnectTimeout = 5 };
            cn = new SqlConnection(b.ConnectionString);
            cn.Open();
        }

        public void Dispose() { cn.Dispose(); if (dm != null && Marshal.IsComObject(dm)) Marshal.ReleaseComObject(dm); }

        object Scalar(string sql, params object[] args)
        {
            using (var cmd = cn.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@p" + i, args[i]);
                object v = cmd.ExecuteScalar();
                return v is DBNull ? null : v;
            }
        }

        public int? GroupId()
        {
            object v = Scalar("SELECT VARGROUPID FROM MCPTVARGROUP WHERE VARGROUPNAME = @p0 AND CONNECTIONID = 0", cfg.TagGroup);
            return v == null ? (int?)null : Convert.ToInt32(v);
        }

        public bool Exists(string tag) { return Scalar("SELECT VARIABLEID FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0", tag) != null; }

        /// <summary>Read-only check of one tag; empty = OK.</summary>
        public List<string> Check(FieldSpec f, int groupId)
        {
            var bad = new List<string>();
            using (var cmd = cn.CreateCommand())
            {
                cmd.CommandText = "SELECT VARIABLETYPEID, CONNECTIONID, VARGROUPID, STARTVALUE, MAXLIMIT, MINLIMIT, VARFLAGS FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0";
                cmd.Parameters.AddWithValue("@p0", f.Tag);
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) { bad.Add(f.Tag + " missing"); return bad; }
                    if (Convert.ToInt32(r[0]) != FloatType) bad.Add(f.Tag + " type " + r[0]);
                    if (Convert.ToInt32(r[1]) != 0) bad.Add(f.Tag + " not internal (connection " + r[1] + ")");
                    if (Convert.ToInt32(r[2]) != groupId) bad.Add(f.Tag + " group " + r[2]);
                    double sv;
                    string start = Convert.ToString(r[3]).Trim();
                    if (!double.TryParse(start, NumberStyles.Float, CultureInfo.InvariantCulture, out sv) || Math.Abs(sv - f.Start) > 1e-6) bad.Add(f.Tag + " STARTVALUE \"" + start + "\"");
                    if (Convert.ToString(r[4]).Trim().Length > 0 || Convert.ToString(r[5]).Trim().Length > 0) bad.Add(f.Tag + " has limits MAX \"" + r[4] + "\" MIN \"" + r[5] + "\"");
                    int flags = Convert.ToInt32(r[6]);
                    if ((flags & HasStartupValue) == 0)
                        bad.Add(f.Tag + " start value not active (VARFLAGS 0x" + flags.ToString("X", CultureInfo.InvariantCulture) + " lacks DM_HAS_STARTUP_VALUE 0x40, Runtime starts it at 0): run 'iofield tags' or 'tag create " + f.Tag + " --start ...'");
                }
            }
            return bad;
        }

        void Connect()
        {
            if (dm != null) return;
            var pm = (ICCProjectConnector)Activator.CreateInstance(Type.GetTypeFromProgID("WinCC.ProjectOrganization.1", true));
            object found = pm.FindProjectByDSN(cfg.Dsn);
            if (found == null) throw new InvalidOperationException("no open project with DSN " + cfg.Dsn);
            var st = (ICCProjectStorage)found;
            string local = Path.GetFullPath(st.LocalPath).TrimEnd('\\');
            if (!string.Equals(local, Path.GetFullPath(cfg.ProjectDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("DSN belongs to " + local + ", config expects " + cfg.ProjectDir);
            dm = (ICCDmAso)st.GetAso("WinCC.CCDmRDPAso.1");
        }

        static object Matrix(object[] row) { var a = new object[row.Length, 1]; for (int i = 0; i < row.Length; i++) a[i, 0] = row[i]; return a; }

        static void Check(object errors, string what)
        {
            if (errors == null || errors is DBNull) return;
            var arr = errors as Array;
            foreach (object e in arr == null ? new[] { errors } : (IEnumerable<object>)new List<object>(Flatten(arr)))
            {
                if (e == null || e is DBNull) continue;
                long code; try { code = Convert.ToInt64(e, CultureInfo.InvariantCulture); } catch { code = 1; }
                if (code != 0) throw new InvalidOperationException(what + ": DM ASO error " + Convert.ToString(e, CultureInfo.InvariantCulture));
            }
        }

        static IEnumerable<object> Flatten(Array a) { foreach (object o in a) yield return o; }

        public int EnsureGroup()
        {
            int? id = GroupId();
            if (id != null) return id.Value;
            Connect();
            object data = Matrix(new object[] { 0, cfg.TagGroup, 0, null, 0 }), force = null, newId;
            Check(dm.GetRwInterface(ENUM_DMDATA.ENUM_DM_TAGGROUP).Create(ref data, 0, ref force, out newId, ENUM_DM_CREATE_FLAGS.ENUM_DM_NOFLAGS), "group " + cfg.TagGroup);
            id = GroupId();
            if (id == null) throw new InvalidOperationException("group " + cfg.TagGroup + " not found after create");
            Console.WriteLine("created tag group " + cfg.TagGroup + " (id " + id + ")");
            return id.Value;
        }

        /// <summary>Creates a 32-bit float internal tag from a Read template of an existing internal float tag.</summary>
        public void Create(FieldSpec f, int groupId)
        {
            Connect();
            object tid = Scalar("SELECT TOP 1 VARIABLEID FROM MCPTVARIABLEDESC WHERE CONNECTIONID = 0 AND VARIABLETYPEID IN (8, 9) ORDER BY VARIABLEID");
            if (tid == null) throw new InvalidOperationException("no internal float tag to use as template");
            object templateId = Convert.ToInt32(tid), fields;
            var rw = dm.GetRwInterface(ENUM_DMDATA.ENUM_DM_TAG);
            Check(rw.Read(ref templateId, 0, out fields), "read template");
            var a = fields as object[];
            if (a == null || a.Length != 32) throw new InvalidOperationException("unsupported tag record (expected 32 fields)");
            var row = (object[])a.Clone();
            row[0] = 0; row[1] = FloatType; row[2] = (FloatType << 24) | (FloatBits << 16); row[3] = f.Tag; row[4] = "";
            row[5] = 0; row[6] = InternalVar | HasStartupValue; row[7] = 0; row[8] = groupId; row[9] = 0; row[10] = FloatBits; row[11] = FloatBits;
            row[12] = f.Start.ToString("R", CultureInfo.InvariantCulture);
            row[21] = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            row[28] = f.Comment;
            object data = Matrix(row), force = null, newId;
            Check(rw.Create(ref data, 0, ref force, out newId, ENUM_DM_CREATE_FLAGS.ENUM_DM_NOFLAGS), "tag " + f.Tag);
            if (!Exists(f.Tag)) throw new InvalidOperationException("tag " + f.Tag + " not found after create");
        }

        /// <summary>Read-only: STARTVALUE is applied at Runtime start (DM_HAS_STARTUP_VALUE set).</summary>
        public bool StartValueActive(string tag)
        {
            object v = Scalar("SELECT VARFLAGS FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0", tag);
            return v != null && (Convert.ToInt32(v) & HasStartupValue) != 0;
        }

        /// <summary>
        /// Existing tag: makes the configured start value effective (STARTVALUE = start, VARFLAGS |= DM_HAS_STARTUP_VALUE) through the DM ASO.
        /// The record must be read with a lock, otherwise Modify returns without error and changes nothing. Returns true when the tag was changed.
        /// </summary>
        public bool EnsureStartValue(FieldSpec f)
        {
            object idv = Scalar("SELECT VARIABLEID FROM MCPTVARIABLEDESC WHERE VARIABLENAME = @p0", f.Tag);
            if (idv == null) throw new InvalidOperationException("tag " + f.Tag + " missing");
            Connect();
            var rw = dm.GetRwInterface(ENUM_DMDATA.ENUM_DM_TAG);
            object id = Convert.ToInt32(idv), fields;
            Check(rw.Read(ref id, 1, out fields), "read " + f.Tag);
            bool modified = false;
            try
            {
                var a = fields as object[];
                if (a == null || a.Length != 32) throw new InvalidOperationException("unsupported tag record (expected 32 fields)");
                int flags = Convert.ToInt32(a[6], CultureInfo.InvariantCulture);
                double sv;
                bool startOk = double.TryParse(Convert.ToString(a[12], CultureInfo.InvariantCulture).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out sv) && Math.Abs(sv - f.Start) <= 1e-6;
                if ((flags & HasStartupValue) != 0 && startOk) return false;
                var row = (object[])a.Clone();
                row[6] = flags | HasStartupValue;
                row[12] = f.Start.ToString("R", CultureInfo.InvariantCulture);
                row[21] = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                object data = row;
                Check(rw.Modify(ref id, ref data, 0, 1), "modify " + f.Tag);   // 1 = unlock
                modified = true;
            }
            finally { if (!modified) try { rw.UnlockRecord(ref id); } catch (COMException) { } }
            if (!StartValueActive(f.Tag)) throw new InvalidOperationException("tag " + f.Tag + ": start value still not active after Modify");
            return true;
        }
    }
}
