using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace AfinadorPC
{
    /// <summary>
    /// Avance de la tarea en curso hacia la barra de progreso de la ventana. Se puede llamar desde
    /// cualquier hilo; sin ventana (modo /auto) no hace nada. Limita los avisos a ~10 por segundo.
    /// </summary>
    static class Work
    {
        static Dispatcher disp;
        static Action<double, string> sink;
        static DateTime last;
        static double lastValue = -1;

        /// <summary>true en cuanto la tarea informa de su avance real (deja de usarse la estimación por tiempo).</summary>
        public static volatile bool Real;

        public static void Attach(Dispatcher d, Action<double, string> s) { disp = d; sink = s; }

        public static void Reset() { Real = false; lastValue = -1; last = DateTime.MinValue; }

        /// <param name="fraction">0 a 1.</param>
        public static void Report(double fraction, string detail = null)
        {
            Real = true;
            var s = sink; var d = disp;
            if (s == null || d == null) return;
            double v = Math.Max(0, Math.Min(1, fraction)) * 100;
            var now = DateTime.Now;
            if (v < 100 && Math.Abs(v - lastValue) < 0.5 && (now - last).TotalMilliseconds < 100) return;
            last = now; lastValue = v;
            d.BeginInvoke(new Action(() => s(v, detail)));
        }

        /// <summary>Paso <paramref name="done"/> de <paramref name="total"/>.</summary>
        public static void Step(int done, int total, string detail = null)
        {
            if (total <= 0) return;
            Report((double)done / total, detail ?? (Fmt.Num(done) + " de " + Fmt.Num(total)));
        }

        /// <summary>
        /// Ejecuta un programa leyendo su salida mientras trabaja y pasa a la barra el último porcentaje que
        /// imprime (DISM: «[====  45.2% ]», defrag /U: «45 % completado»). Devuelve el código de salida.
        /// </summary>
        public static int RunWithPercent(string exe, string args, out string output, int timeoutMs, Encoding enc = null)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            if (enc != null) { psi.StandardOutputEncoding = enc; psi.StandardErrorEncoding = enc; }
            var sb = new StringBuilder();
            var rx = new Regex(@"(\d{1,3}(?:[.,]\d+)?)\s*%");
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                var line = new StringBuilder();
                int c;
                var r = p.StandardOutput;
                while ((c = r.Read()) >= 0)
                {
                    char ch = (char)c;
                    sb.Append(ch);
                    if (ch == '\r' || ch == '\n')
                    {
                        var m = rx.Match(line.ToString());
                        double v;
                        if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v <= 100)
                            Report(v / 100);
                        line.Clear();
                    }
                    else line.Append(ch);
                }
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "Tiempo de espera agotado"; return -1; }
                output = (sb + "\n" + err.Result).Trim();
                return p.ExitCode;
            }
        }
    }
}
