using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace IslaDesktop
{
    internal sealed class CcUsage
    {
        const string Lib = "winsqlite3.dll";
        [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Lib)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int size, out IntPtr stmt, IntPtr tail);
        [DllImport(Lib)] static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);
        [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib)] static extern long sqlite3_column_int64(IntPtr stmt, int column);
        [DllImport(Lib)] static extern double sqlite3_column_double(IntPtr stmt, int column);
        [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);

        internal long Tokens, ZeroCostTokens, Latest;
        internal decimal Dollars;

        // Codex (1) already includes cached reads in input. AGY and DSH (2) report them separately.
        const string Query = @"WITH usage AS (
            SELECT input_tokens + output_tokens + cache_creation_tokens +
                CASE WHEN input_token_semantics = 1 THEN 0 ELSE cache_read_tokens END AS tokens,
                CAST(total_cost_usd AS REAL) AS usd, created_at
            FROM proxy_request_logs WHERE created_at >= ?1 AND created_at < ?2
        ) SELECT SUM(tokens), SUM(usd), SUM(CASE WHEN COALESCE(usd,0)=0 THEN tokens ELSE 0 END),
                 MAX(created_at) FROM usage";

        internal static CcUsage Read(string path, long start, long end)
        {
            if (!File.Exists(path)) return null;
            IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
            try
            {
                const int ReadOnly = 1, Row = 100;
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"), out db, ReadOnly, IntPtr.Zero) != 0 ||
                    sqlite3_busy_timeout(db, 750) != 0 ||
                    sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(Query+"\0"), -1, out stmt, IntPtr.Zero) != 0 ||
                    sqlite3_bind_int64(stmt, 1, start) != 0 || sqlite3_bind_int64(stmt, 2, end) != 0 ||
                    sqlite3_step(stmt) != Row) return null;
                return new CcUsage {
                    Tokens = sqlite3_column_int64(stmt, 0), Dollars = (decimal)sqlite3_column_double(stmt, 1),
                    ZeroCostTokens = sqlite3_column_int64(stmt, 2), Latest = sqlite3_column_int64(stmt, 3)
                };
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
            finally
            {
                if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
        }
    }
}
