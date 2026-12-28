using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AfinadorPC
{
    /// <summary>Acceso mínimo a SQLite usando winsqlite3.dll, que viene incluido en Windows 10/11.</summary>
    sealed class SqliteDb : IDisposable
    {
        const string Lib = "winsqlite3.dll";
        const CallingConvention CC = CallingConvention.StdCall;

        [DllImport(Lib, CallingConvention = CC)] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib, CallingConvention = CC)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Lib, CallingConvention = CC)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport(Lib, CallingConvention = CC)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib, CallingConvention = CC)] static extern long sqlite3_column_int64(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CC)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib, CallingConvention = CC)] static extern IntPtr sqlite3_errmsg(IntPtr db);
        [DllImport(Lib, CallingConvention = CC)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        const int SQLITE_ROW = 100, SQLITE_DONE = 101;
        IntPtr db;

        public SqliteDb(string path, bool readOnly)
        {
            int rc = sqlite3_open_v2(U8(path), out db, readOnly ? 1 : 2, IntPtr.Zero);
            if (rc != 0)
            {
                string m = Err();
                Dispose();
                throw new Exception("SQLite: " + m);
            }
            sqlite3_busy_timeout(db, 4000);
        }

        static byte[] U8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }

        string Err()
        {
            if (db == IntPtr.Zero) return "no se pudo abrir la base de datos";
            IntPtr p = sqlite3_errmsg(db);
            if (p == IntPtr.Zero) return "";
            int n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n];
            Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b);
        }

        public void Exec(string sql)
        {
            IntPtr st;
            if (sqlite3_prepare_v2(db, U8(sql), -1, out st, IntPtr.Zero) != 0) throw new Exception(Err());
            try
            {
                int rc;
                do { rc = sqlite3_step(st); } while (rc == SQLITE_ROW);
                if (rc != SQLITE_DONE) throw new Exception(Err());
            }
            finally { sqlite3_finalize(st); }
        }

        public bool TryExec(string sql)
        {
            try { Exec(sql); return true; } catch { return false; }
        }

        public long Scalar(string sql)
        {
            IntPtr st;
            if (sqlite3_prepare_v2(db, U8(sql), -1, out st, IntPtr.Zero) != 0) throw new Exception(Err());
            try { return sqlite3_step(st) == SQLITE_ROW ? sqlite3_column_int64(st, 0) : 0; }
            finally { sqlite3_finalize(st); }
        }

        public void Dispose()
        {
            if (db != IntPtr.Zero) { sqlite3_close_v2(db); db = IntPtr.Zero; }
        }
    }
}
