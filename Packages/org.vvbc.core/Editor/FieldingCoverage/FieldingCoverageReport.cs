using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace VVBC.Editor
{
    // Writes a FieldingCoverage run: shots.csv (one row per shot), summary.csv and summary.md
    // (aggregates and reference metrics), report.html (self-contained charts and tables).
    internal static class FieldingCoverageReport
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static string F(float v, int d = 2) => float.IsNaN(v) || float.IsInfinity(v) ? "" : v.ToString("F" + d, Inv);

        internal sealed class Summary
        {
            public float[] speeds;
            public Dictionary<float, List<FieldingCoverage.Shot>> bySpeed;
            public float[] angles, sprays;
            public Dictionary<(float, float), float> transition = new Dictionary<(float, float), float>(); // NaN = never a hit
            public int nonMonotonic;
            public float medianTransition;   // NaN: more than half the cells are never a hit
            public float[] crossing = new float[3]; // hit rate above 10 / 20 / 30 %
            public float vMid, rateLow, rateHigh;
        }

        internal static string Write(FieldingCoverage.Run run)
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", run.settings.outputRoot,
                run.started.ToString("yyyyMMdd-HHmmss", Inv)));
            Directory.CreateDirectory(root);
            Summary s = Summarise(run);
            File.WriteAllText(Path.Combine(root, "shots.csv"), ShotsCsv(run), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(root, "summary.csv"), SummaryCsv(run, s), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(root, "summary.md"), SummaryMarkdown(run, s), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(root, "report.html"), Html(run, s), new UTF8Encoding(false));
            return root;
        }

        private static float Rate(IEnumerable<FieldingCoverage.Shot> shots)
        {
            int n = 0, h = 0;
            foreach (var x in shots) { n++; if (x.hit) h++; }
            return n == 0 ? float.NaN : (float)h / n;
        }

        internal static Summary Summarise(FieldingCoverage.Run run)
        {
            var s = new Summary();
            s.bySpeed = run.shots.GroupBy(x => x.speed).ToDictionary(g => g.Key, g => g.ToList());
            s.speeds = s.bySpeed.Keys.OrderBy(v => v).ToArray();
            s.angles = run.shots.Select(x => x.angle).Distinct().OrderBy(v => v).ToArray();
            s.sprays = run.shots.Select(x => x.spray).Distinct().OrderBy(v => v).ToArray();
            var cells = new List<float>();
            foreach (var g in run.shots.GroupBy(x => (x.angle, x.spray)))
            {
                var ordered = g.OrderBy(x => x.speed).ToList();
                int first = ordered.FindIndex(x => x.hit);
                float t = first < 0 ? float.NaN : ordered[first].speed;
                s.transition[g.Key] = t;
                if (first >= 0 && ordered.Skip(first).Any(x => !x.hit)) s.nonMonotonic++;
                cells.Add(first < 0 ? float.PositiveInfinity : t);
            }
            cells.Sort();
            float median = cells.Count == 0 ? float.NaN : cells.Count % 2 == 1 ? cells[cells.Count / 2]
                : (cells[cells.Count / 2 - 1] + cells[cells.Count / 2]) * 0.5f;
            s.medianTransition = float.IsInfinity(median) ? float.NaN : median;
            float[] rates = s.speeds.Select(v => Rate(s.bySpeed[v])).ToArray();
            float[] levels = { 0.1f, 0.2f, 0.3f };
            for (int i = 0; i < levels.Length; i++) s.crossing[i] = Crossing(s.speeds, rates, levels[i]);
            s.rateLow = rates.Length > 0 ? rates[0] : float.NaN;
            s.rateHigh = rates.Length > 0 ? rates[rates.Length - 1] : float.NaN;
            s.vMid = Crossing(s.speeds, rates, (s.rateLow + s.rateHigh) * 0.5f);
            return s;
        }

        // The first speed (linearly interpolated) at which the rate reaches the level; NaN if never.
        private static float Crossing(float[] speeds, float[] rates, float level)
        {
            if (rates.Length == 0 || float.IsNaN(level)) return float.NaN;
            if (rates[0] >= level) return speeds[0];
            for (int i = 1; i < rates.Length; i++)
                if (rates[i] >= level)
                    return speeds[i - 1] + (speeds[i] - speeds[i - 1]) * (level - rates[i - 1]) / Mathf.Max(0.000001f, rates[i] - rates[i - 1]);
            return float.NaN;
        }

        // ---- CSV ----------------------------------------------------------------------------

        private static string ShotsCsv(FieldingCoverage.Run run)
        {
            var b = new StringBuilder();
            b.AppendLine("speed_kmh,launch_deg,spray_deg,spin_rpm,spin,type,outcome,reason,fielder,field_x_m,field_y_m,"
                + "first_contact_x_m,first_contact_y_m,first_contact_s,t_reaction_s,t_run_s,t_ball_s,slack_s,t_transfer_s,t_throw_s,t_out_s,t_runner_s,margin_s,air_deficit_s,air_best");
            float reaction = run.settings.Reaction;
            foreach (var x in run.shots)
            {
                b.Append(F(x.speed, 0)).Append(',').Append(F(x.angle, 0)).Append(',').Append(F(x.spray, 0)).Append(',')
                    .Append(F(x.spinRpm, 0)).Append(',').Append(x.spinRpm <= 0f ? "none" : x.topspin ? "top" : "back").Append(',')
                    .Append(x.type).Append(',').Append(x.hit ? "hit" : "out").Append(',').Append(x.reason).Append(',').Append(x.fielder).Append(',')
                    .Append(F(x.fieldPoint.x)).Append(',').Append(F(x.fieldPoint.y)).Append(',')
                    .Append(x.firstContactTime < 0f ? "," : F(x.firstContact.x) + "," + F(x.firstContact.y)).Append(',')
                    .Append(x.firstContactTime < 0f ? "" : F(x.firstContactTime, 3)).Append(',')
                    .Append(x.fielder.Length > 0 ? F(reaction, 4) : "").Append(',')
                    .Append(x.tRun < 0f ? "" : F(x.tRun, 3)).Append(',').Append(x.tBall < 0f ? "" : F(x.tBall, 3)).Append(',')
                    .Append(F(x.tSlack, 3)).Append(',')
                    .Append(x.tOut < 0f ? "" : F(x.tTransfer, 2)).Append(',').Append(x.tThrow < 0f ? "" : F(x.tThrow, 3)).Append(',')
                    .Append(x.tOut < 0f ? "" : F(x.tOut, 3)).Append(',').Append(F(x.tRunner, 3)).Append(',').Append(F(x.margin, 3)).Append(',')
                    .Append(F(x.airDeficit, 3)).Append(',').Append(x.airBest).AppendLine();
            }
            return b.ToString();
        }

        private static string SummaryCsv(FieldingCoverage.Run run, Summary s)
        {
            var b = new StringBuilder();
            b.Append("speed_kmh,shots,hits,hit_rate");
            foreach (string t in FieldingCoverage.Types) b.Append(',').Append(t).Append("_shots,").Append(t).Append("_hit_rate");
            foreach (string r in FieldingCoverage.Reasons) b.Append(',').Append(r.Replace(' ', '_'));
            foreach (var p in FieldingCoverage.Positions) b.Append(",outs_").Append(p.name);
            b.AppendLine();
            foreach (float v in s.speeds)
            {
                var list = s.bySpeed[v];
                b.Append(F(v, 0)).Append(',').Append(list.Count).Append(',').Append(list.Count(x => x.hit)).Append(',').Append(F(Rate(list), 4));
                foreach (string t in FieldingCoverage.Types)
                {
                    var typed = list.Where(x => x.type == t).ToList();
                    b.Append(',').Append(typed.Count).Append(',').Append(F(Rate(typed), 4));
                }
                foreach (string r in FieldingCoverage.Reasons) b.Append(',').Append(list.Count(x => x.reason == r));
                foreach (var p in FieldingCoverage.Positions) b.Append(',').Append(list.Count(x => !x.hit && x.fielder == p.name));
                b.AppendLine();
            }
            return b.ToString();
        }

        // ---- Markdown ---------------------------------------------------------------------

        private static string Pct(float r) => float.IsNaN(r) ? "-" : (r * 100f).ToString("F1", Inv) + "%";
        private static string Kmh(float v) => float.IsNaN(v) ? "not reached" : v.ToString("F1", Inv) + " km/h";

        private static IEnumerable<(string, string)> Conditions(FieldingCoverage.Run run)
        {
            var c = run.settings;
            yield return ("Scene", run.scenePath);
            yield return ("Grid", $"{F(c.speedMin, 0)}-{F(c.speedMax, 0)} km/h step {F(c.speedStep, 0)}; launch {F(c.angleMin, 0)}..{F(c.angleMax, 0)}° step {F(c.angleStep, 0)}; spray {F(c.sprayMin, 0)}..{F(c.sprayMax, 0)}° step {F(c.sprayStep, 0)} (+ = right field); equal weights; {run.shots.Count} shots");
            yield return ("Batted spin", $"level swing: yn = (12 - L) / 38, max {F(c.maxSpinRpm, 0)} rpm x spin curve, topspin below 12°, backspin above; half-life {F(c.battedSpinHalfLife, 1)} s");
            yield return ("Ball", $"drag {c.drag.ToString(Inv)}, magnus {c.magnus.ToString(Inv)}, bounce spin {F(c.bounceRetention)}, rolling drag {F(c.rollingDrag)}, radius {F(c.ballRadius, 4)} m; launch {F(c.contactHeight)} m above home; PhysX step {F(Time.fixedDeltaTime, 3)} s");
            yield return ("Field", $"{run.colliders} colliders copied, {run.homeRunZones} home run zones");
            yield return ("Fielder reaction", $"{F(c.syncDelay, 3)} sync + {F(c.judgement, 3)} judgement + {F(c.frame, 4)} frame = {F(c.Reaction, 4)} s");
            yield return ("Catch range", $"cylinder r {F(c.reachRadius)} m up to {F(c.cylinderTop)} m, hemisphere up to {F(c.reachTop)} m (centred on the body); reach shortens the run");
            yield return ("Fielder profile", $"max {F(c.fielderMax)} m/s, accel {F(c.fielderAcceleration)} m/s², initial {F(c.fielderInitial)} m/s");
            yield return ("Runner", $"reaction {F(c.runnerReaction)} s + {F(c.baseDistance)} m at max {F(c.runnerMax)}, accel {F(c.runnerAcceleration)}, initial {F(c.runnerInitial)}");
            yield return ("Throw", $"transfer {F(c.transfer)} s, {F(c.throwKmh, 0)} km/h (FieldingMath.SolveLaunchElevation, spin {F(c.throwSpinRpm, 0)} rpm), release {F(c.releaseHeight)} m -> first base at {F(c.bagHeight)} m; the first baseman runs to the bag");
            yield return ("Rules", "air catch = out; home run zone before a bounce = home run; the first fielder to reach a bounced ball: outfielder = hit, infielder = throw against the runner; no errors, no fouls, no catcher");
            yield return ("Run", $"{run.started:yyyy-MM-dd HH:mm:ss}, {run.seconds:F0} s");
            foreach (string note in run.notes) yield return ("Note", note);
        }

        private static string SummaryMarkdown(FieldingCoverage.Run run, Summary s)
        {
            var b = new StringBuilder();
            b.AppendLine("# Fielding coverage report").AppendLine();
            b.AppendLine("Results for review: no pass criterion. See docs/development/fielding-balance.md.").AppendLine();
            b.AppendLine("## Reference metrics").AppendLine();
            b.AppendLine("| Metric | Value |").AppendLine("|---|---|");
            b.AppendLine($"| Hit rate at {F(s.speeds.FirstOrDefault(), 0)} / {F(s.speeds.LastOrDefault(), 0)} km/h | {Pct(s.rateLow)} / {Pct(s.rateHigh)} |");
            b.AppendLine($"| v_mid (hit rate halfway between them) | {Kmh(s.vMid)} |");
            b.AppendLine($"| Hit rate first above 10 / 20 / 30% | {Kmh(s.crossing[0])} / {Kmh(s.crossing[1])} / {Kmh(s.crossing[2])} |");
            b.AppendLine($"| Median per-cell transition speed (lowest speed that is a hit) | {(float.IsNaN(s.medianTransition) ? "above the grid" : Kmh(s.medianTransition))} |");
            b.AppendLine($"| Cells with an out above their transition speed | {s.nonMonotonic} of {s.transition.Count} |").AppendLine();
            b.AppendLine("## Hit rate by speed").AppendLine();
            b.Append("| km/h | all |");
            foreach (string t in FieldingCoverage.Types) b.Append(' ').Append(t).Append(" |");
            foreach (string r in FieldingCoverage.Reasons) b.Append(' ').Append(r).Append(" |");
            b.AppendLine();
            b.Append("|---:|---:|");
            for (int i = 0; i < FieldingCoverage.Types.Length + FieldingCoverage.Reasons.Length; i++) b.Append("---:|");
            b.AppendLine();
            foreach (float v in s.speeds)
            {
                var list = s.bySpeed[v];
                b.Append("| ").Append(F(v, 0)).Append(" | ").Append(Pct(Rate(list))).Append(" |");
                foreach (string t in FieldingCoverage.Types) b.Append(' ').Append(Pct(Rate(list.Where(x => x.type == t)))).Append(" |");
                foreach (string r in FieldingCoverage.Reasons) b.Append(' ').Append(list.Count(x => x.reason == r)).Append(" |");
                b.AppendLine();
            }
            b.AppendLine().AppendLine("## Outs by fielder").AppendLine();
            b.Append("| km/h |");
            foreach (var p in FieldingCoverage.Positions) b.Append(' ').Append(p.name).Append(" |");
            b.AppendLine().Append("|---:|");
            foreach (var _ in FieldingCoverage.Positions) b.Append("---:|");
            b.AppendLine();
            foreach (float v in s.speeds)
            {
                b.Append("| ").Append(F(v, 0)).Append(" |");
                foreach (var p in FieldingCoverage.Positions) b.Append(' ').Append(s.bySpeed[v].Count(x => !x.hit && x.fielder == p.name)).Append(" |");
                b.AppendLine();
            }
            b.AppendLine().AppendLine("## Fielders").AppendLine().AppendLine("| Position | Depth | Angle | x (m, right) | y (m, centre) |").AppendLine("|---|---:|---:|---:|---:|");
            for (int i = 0; i < FieldingCoverage.Positions.Length; i++)
            {
                var p = FieldingCoverage.Positions[i];
                Vector3 d = run.fielders[i] - run.home;
                b.AppendLine($"| {p.name} | {F(p.depthFeet, 0)} ft ({F(p.depthFeet * FieldingCoverage.FeetToMetres, 1)} m) | {F(p.angle, 0)}° | {F(Vector3.Dot(d, run.right), 1)} | {F(Vector3.Dot(d, run.centre), 1)} |");
            }
            b.AppendLine().AppendLine("## Run conditions").AppendLine().AppendLine("| | |").AppendLine("|---|---|");
            foreach (var (k, v) in Conditions(run)) b.AppendLine($"| {k} | {v} |");
            return b.ToString();
        }

        // ---- HTML -------------------------------------------------------------------------

        private static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");

        private const string Style = @"
.viz-root{color-scheme:light;--surface-1:#ffffff;--surface-2:#f6f6f6;--text-primary:#191919;--text-secondary:#666666;--grid:#e4e4e4;--axis:#9c9c9c;--empty:#efefef;
--s1:#257de0;--s2:#f47230;--s3:#00b894;--s4:#f2a600;--s5:#ee7fac;--s6:#008a17;
--q1:#cce3fd;--q2:#9dc8f7;--q3:#6aabf1;--q4:#338ced;--q5:#2370cd;--q6:#1757ac;--q7:#0e3d7e;}
@media (prefers-color-scheme:dark){:root:where(:not([data-theme=light])) .viz-root{color-scheme:dark;--surface-1:#191919;--surface-2:#222222;--text-primary:#efefef;--text-secondary:#9c9c9c;--grid:#333333;--axis:#666666;--empty:#383838;
--s1:#338ced;--s2:#e76624;--s3:#00a888;--s4:#d28e05;--s5:#e24d8b;--s6:#0aac23;
--q1:#0e3d7e;--q2:#1757ac;--q3:#2370cd;--q4:#338ced;--q5:#6aabf1;--q6:#9dc8f7;--q7:#cce3fd;}}
body{margin:0}
.viz-root{background:var(--surface-1);color:var(--text-primary);font:14px/1.45 system-ui,-apple-system,'Segoe UI',sans-serif;padding:24px 32px;max-width:1200px}
h1{font-size:22px;margin:0 0 4px}h2{font-size:17px;margin:32px 0 8px}p.sub,.note{color:var(--text-secondary);margin:0 0 12px}
table{border-collapse:collapse;margin:8px 0}td,th{padding:4px 10px;border-bottom:1px solid var(--grid);text-align:right;font-variant-numeric:tabular-nums}
th{color:var(--text-secondary);font-weight:600}td:first-child,th:first-child{text-align:left}
.tiles{display:flex;flex-wrap:wrap;gap:12px;margin:12px 0}.tile{background:var(--surface-2);border-radius:8px;padding:10px 14px;min-width:150px}
.tile .v{font-size:22px;font-weight:600}.tile .k{color:var(--text-secondary);font-size:12px}
.legend{display:flex;flex-wrap:wrap;gap:14px;margin:4px 0 8px;color:var(--text-secondary);font-size:12px}.legend span::before{content:'';display:inline-block;width:10px;height:10px;border-radius:2px;margin-right:6px;background:var(--c)}
svg text{fill:var(--text-secondary);font-size:11px}.multi{display:flex;flex-wrap:wrap;gap:10px}.multi figure{margin:0}.multi figcaption{font-size:12px;color:var(--text-secondary)}
details{margin:8px 0}summary{cursor:pointer;color:var(--text-secondary)}
";

        private static string Html(FieldingCoverage.Run run, Summary s)
        {
            var b = new StringBuilder();
            b.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Fielding coverage report</title><style>")
                .Append(Style).Append("</style></head><body><div class=\"viz-root\">");
            b.Append("<h1>Fielding coverage report</h1><p class=\"sub\">").Append(Esc(run.started.ToString("yyyy-MM-dd HH:mm", Inv)))
                .Append(" · ").Append(run.shots.Count).Append(" shots · results for review, no pass criterion</p>");
            // Reference metrics as tiles.
            b.Append("<div class=\"tiles\">");
            Tile(b, "v_mid (halfway " + Pct(s.rateLow) + " → " + Pct(s.rateHigh) + ")", Kmh(s.vMid));
            Tile(b, "hit rate above 10%", Kmh(s.crossing[0]));
            Tile(b, "hit rate above 20%", Kmh(s.crossing[1]));
            Tile(b, "hit rate above 30%", Kmh(s.crossing[2]));
            Tile(b, "median cell transition", float.IsNaN(s.medianTransition) ? "above the grid" : Kmh(s.medianTransition));
            b.Append("</div>");

            b.Append("<h2>Hit rate by exit speed</h2><p class=\"note\">Share of hits among the shots of each speed; by Statcast type (launch angle: grounder &lt; 10°, liner &lt; 25°, fly &lt; 50°, popup).</p>");
            HitRateChart(b, s);
            b.Append("<h2>Outcome reasons by exit speed</h2><p class=\"note\">Share of the shots at each speed. Outs: caught, ground out. Hits: the rest.</p>");
            ReasonChart(b, s);
            b.Append("<h2>Transition speed per cell</h2><p class=\"note\">Lowest exit speed at which a launch angle × spray cell becomes a hit (gray: never within the grid). ")
                .Append(s.nonMonotonic).Append(" of ").Append(s.transition.Count).Append(" cells have an out again above it.</p>");
            TransitionHeatmap(b, s);
            b.Append("<h2>Distribution of transition speeds</h2>");
            TransitionHistogram(b, s);
            b.Append("<h2>Outcome per cell, by speed</h2><p class=\"note\">Blue: hit; gray: out. x: spray (left field ← → right field), y: launch angle.</p><div class=\"multi\">");
            foreach (float v in s.speeds) OutcomeMap(b, s, v);
            b.Append("</div>");
            b.Append("<h2>Where the ball was reached</h2><p class=\"note\">Fielding point of outs and the point of the deciding event for hits (catch, fielding, the ball's rest or home run exit); fielders as rings. Metres: x right, y toward centre field.</p><div class=\"multi\">");
            foreach (float v in new[] { s.speeds.First(), s.speeds[s.speeds.Length / 2], s.speeds.Last() }.Distinct()) FieldScatter(b, run, s, v);
            b.Append("</div>");

            b.Append("<h2>Tables</h2><details open><summary>Hit rate and reasons by speed</summary><table><tr><th>km/h</th><th>all</th>");
            foreach (string t in FieldingCoverage.Types) b.Append("<th>").Append(t).Append("</th>");
            foreach (string r in FieldingCoverage.Reasons) b.Append("<th>").Append(r).Append("</th>");
            b.Append("</tr>");
            foreach (float v in s.speeds)
            {
                var list = s.bySpeed[v];
                b.Append("<tr><td>").Append(F(v, 0)).Append("</td><td>").Append(Pct(Rate(list))).Append("</td>");
                foreach (string t in FieldingCoverage.Types) b.Append("<td>").Append(Pct(Rate(list.Where(x => x.type == t)))).Append("</td>");
                foreach (string r in FieldingCoverage.Reasons) b.Append("<td>").Append(list.Count(x => x.reason == r)).Append("</td>");
                b.Append("</tr>");
            }
            b.Append("</table></details><details><summary>Outs by fielder</summary><table><tr><th>km/h</th>");
            foreach (var p in FieldingCoverage.Positions) b.Append("<th>").Append(p.name).Append("</th>");
            b.Append("</tr>");
            foreach (float v in s.speeds)
            {
                b.Append("<tr><td>").Append(F(v, 0)).Append("</td>");
                foreach (var p in FieldingCoverage.Positions) b.Append("<td>").Append(s.bySpeed[v].Count(x => !x.hit && x.fielder == p.name)).Append("</td>");
                b.Append("</tr>");
            }
            b.Append("</table></details><h2>Run conditions</h2><table>");
            foreach (var (k, v) in Conditions(run)) b.Append("<tr><th>").Append(Esc(k)).Append("</th><td style=\"text-align:left\">").Append(Esc(v)).Append("</td></tr>");
            b.Append("<tr><th>Fielders</th><td style=\"text-align:left\">");
            foreach (var p in FieldingCoverage.Positions) b.Append(Esc($"{p.name} {F(p.depthFeet, 0)} ft {F(p.angle, 0)}°; "));
            b.Append("</td></tr></table></div></body></html>");
            return b.ToString();
        }

        private static void Tile(StringBuilder b, string k, string v)
        {
            b.Append("<div class=\"tile\"><div class=\"v\">").Append(Esc(v)).Append("</div><div class=\"k\">").Append(Esc(k)).Append("</div></div>");
        }

        private static string N(float v) => v.ToString("F1", Inv);

        // Shared plot frame: x over speeds, y 0..yMax; returns mapping functions.
        private sealed class Frame
        {
            public float x0, x1, y0, y1, left = 48, right = 16, top = 12, bottom = 34, width, height;
            public float X(float v) => left + (v - x0) / Mathf.Max(0.0001f, x1 - x0) * (width - left - right);
            public float Y(float v) => height - bottom - (v - y0) / Mathf.Max(0.0001f, y1 - y0) * (height - top - bottom);
        }

        private static void Axes(StringBuilder b, Frame f, IEnumerable<float> xs, string xLabel, float yStep, Func<float, string> yText)
        {
            for (float y = f.y0; y <= f.y1 + 0.0001f; y += yStep)
            {
                b.Append($"<line x1=\"{N(f.left)}\" x2=\"{N(f.width - f.right)}\" y1=\"{N(f.Y(y))}\" y2=\"{N(f.Y(y))}\" stroke=\"var(--grid)\" stroke-width=\"1\"/>");
                b.Append($"<text x=\"{N(f.left - 6)}\" y=\"{N(f.Y(y) + 4)}\" text-anchor=\"end\">{yText(y)}</text>");
            }
            foreach (float x in xs) b.Append($"<text x=\"{N(f.X(x))}\" y=\"{N(f.height - f.bottom + 16)}\" text-anchor=\"middle\">{F(x, 0)}</text>");
            b.Append($"<text x=\"{N((f.left + f.width - f.right) / 2)}\" y=\"{N(f.height - 2)}\" text-anchor=\"middle\">{xLabel}</text>");
        }

        private static void HitRateChart(StringBuilder b, Summary s)
        {
            string[] names = new[] { "all" }.Concat(FieldingCoverage.Types).ToArray();
            var series = new List<float[]>();
            series.Add(s.speeds.Select(v => Rate(s.bySpeed[v])).ToArray());
            foreach (string t in FieldingCoverage.Types) series.Add(s.speeds.Select(v => Rate(s.bySpeed[v].Where(x => x.type == t))).ToArray());
            b.Append("<div class=\"legend\">");
            for (int i = 0; i < names.Length; i++) b.Append($"<span style=\"--c:var(--s{i + 1})\">{names[i]}</span>");
            b.Append("</div>");
            var f = new Frame { x0 = s.speeds.First(), x1 = s.speeds.Last(), y0 = 0, y1 = 1, width = 760, height = 300, right = 70 };
            b.Append($"<svg viewBox=\"0 0 {f.width} {f.height}\" width=\"{f.width}\" height=\"{f.height}\" role=\"img\" aria-label=\"Hit rate by exit speed\">");
            Axes(b, f, s.speeds, "exit speed (km/h)", 0.2f, y => (y * 100).ToString("F0", Inv) + "%");
            for (int i = 0; i < series.Count; i++)
            {
                var pts = new List<string>();
                for (int k = 0; k < s.speeds.Length; k++) if (!float.IsNaN(series[i][k])) pts.Add(N(f.X(s.speeds[k])) + "," + N(f.Y(series[i][k])));
                b.Append($"<polyline fill=\"none\" stroke=\"var(--s{i + 1})\" stroke-width=\"{(i == 0 ? 3 : 2)}\" stroke-linejoin=\"round\" points=\"{string.Join(" ", pts)}\"/>");
                for (int k = 0; k < s.speeds.Length; k++)
                {
                    if (float.IsNaN(series[i][k])) continue;
                    b.Append($"<circle cx=\"{N(f.X(s.speeds[k]))}\" cy=\"{N(f.Y(series[i][k]))}\" r=\"4\" fill=\"var(--s{i + 1})\" stroke=\"var(--surface-1)\" stroke-width=\"2\"><title>{names[i]} · {F(s.speeds[k], 0)} km/h · {Pct(series[i][k])}</title></circle>");
                }
                float lastRate = series[i][s.speeds.Length - 1];
                if (i == 0 && !float.IsNaN(lastRate))
                    b.Append($"<text x=\"{N(f.X(s.speeds.Last()) + 8)}\" y=\"{N(f.Y(lastRate) + 4)}\" style=\"fill:var(--text-primary)\">all {Pct(lastRate)}</text>");
            }
            b.Append("</svg>");
        }

        private static void ReasonChart(StringBuilder b, Summary s)
        {
            b.Append("<div class=\"legend\">");
            for (int i = 0; i < FieldingCoverage.Reasons.Length; i++) b.Append($"<span style=\"--c:var(--s{i + 1})\">{FieldingCoverage.Reasons[i]}</span>");
            b.Append("</div>");
            float width = 760, height = 300, left = 48, bottom = 34, top = 12;
            float slot = (width - left - 16) / s.speeds.Length;
            float bar = Mathf.Min(48f, slot * 0.6f);
            b.Append($"<svg viewBox=\"0 0 {width} {height}\" width=\"{width}\" height=\"{height}\" role=\"img\" aria-label=\"Outcome reasons by exit speed\">");
            float plot = height - top - bottom;
            for (int g = 0; g <= 5; g++)
            {
                float y = height - bottom - plot * g / 5f;
                b.Append($"<line x1=\"{left}\" x2=\"{width - 16}\" y1=\"{N(y)}\" y2=\"{N(y)}\" stroke=\"var(--grid)\"/><text x=\"{left - 6}\" y=\"{N(y + 4)}\" text-anchor=\"end\">{g * 20}%</text>");
            }
            for (int k = 0; k < s.speeds.Length; k++)
            {
                var list = s.bySpeed[s.speeds[k]];
                float x = left + slot * k + (slot - bar) / 2f;
                float y = height - bottom;
                for (int i = 0; i < FieldingCoverage.Reasons.Length; i++)
                {
                    int count = list.Count(z => z.reason == FieldingCoverage.Reasons[i]);
                    if (count == 0) continue;
                    float h = plot * count / (float)list.Count;
                    // 2 px surface gap between stacked segments.
                    float drawn = Mathf.Max(0.5f, h - 2f);
                    b.Append($"<rect x=\"{N(x)}\" y=\"{N(y - h + (h - drawn))}\" width=\"{N(bar)}\" height=\"{N(drawn)}\" fill=\"var(--s{i + 1})\"><title>{F(s.speeds[k], 0)} km/h · {FieldingCoverage.Reasons[i]} · {count} ({Pct(count / (float)list.Count)})</title></rect>");
                    y -= h;
                }
                b.Append($"<text x=\"{N(x + bar / 2)}\" y=\"{height - bottom + 16}\" text-anchor=\"middle\">{F(s.speeds[k], 0)}</text>");
            }
            b.Append($"<text x=\"{N((left + width) / 2)}\" y=\"{height - 2}\" text-anchor=\"middle\">exit speed (km/h)</text></svg>");
        }

        private static string Ramp(Summary s, float v)
        {
            if (float.IsNaN(v)) return "var(--empty)";
            float t = (v - s.speeds.First()) / Mathf.Max(0.0001f, s.speeds.Last() - s.speeds.First());
            int step = 7 - Mathf.Clamp(Mathf.RoundToInt(t * 6f), 0, 6); // fast transition = light, slow = dark
            return "var(--q" + step + ")";
        }

        private static void Grid(StringBuilder b, Summary s, float cell, Func<float, float, (string fill, string title)> paint, bool labels)
        {
            float left = labels ? 40 : 6, top = 6;
            float width = left + s.sprays.Length * cell + 6, height = top + s.angles.Length * cell + (labels ? 30 : 6);
            b.Append($"<svg viewBox=\"0 0 {N(width)} {N(height)}\" width=\"{N(width)}\" height=\"{N(height)}\">");
            for (int i = 0; i < s.angles.Length; i++)
            {
                float a = s.angles[s.angles.Length - 1 - i];
                for (int j = 0; j < s.sprays.Length; j++)
                {
                    var (fill, title) = paint(a, s.sprays[j]);
                    b.Append($"<rect x=\"{N(left + j * cell)}\" y=\"{N(top + i * cell)}\" width=\"{N(cell - 1)}\" height=\"{N(cell - 1)}\" fill=\"{fill}\"><title>{Esc(title)}</title></rect>");
                }
                if (labels && Mathf.RoundToInt(a) % 10 == 0) b.Append($"<text x=\"{N(left - 4)}\" y=\"{N(top + i * cell + cell - 2)}\" text-anchor=\"end\">{F(a, 0)}°</text>");
            }
            if (labels)
            {
                for (int j = 0; j < s.sprays.Length; j++)
                    if (Mathf.RoundToInt(s.sprays[j]) % 20 == 0) b.Append($"<text x=\"{N(left + j * cell + cell / 2)}\" y=\"{N(top + s.angles.Length * cell + 14)}\" text-anchor=\"middle\">{F(s.sprays[j], 0)}°</text>");
                b.Append($"<text x=\"{N(left + s.sprays.Length * cell / 2)}\" y=\"{N(height - 2)}\" text-anchor=\"middle\">spray (← left field · right field →)</text>");
            }
            b.Append("</svg>");
        }

        private static void TransitionHeatmap(StringBuilder b, Summary s)
        {
            b.Append("<div class=\"legend\">");
            foreach (float v in s.speeds) b.Append($"<span style=\"--c:{Ramp(s, v)}\">{F(v, 0)}</span>");
            b.Append("<span style=\"--c:var(--empty)\">never</span></div>");
            Grid(b, s, 14f, (a, d) =>
            {
                float t = s.transition.TryGetValue((a, d), out float v) ? v : float.NaN;
                return (Ramp(s, t), $"launch {F(a, 0)}°, spray {F(d, 0)}°: " + (float.IsNaN(t) ? "never a hit" : "hit from " + F(t, 0) + " km/h"));
            }, true);
        }

        private static void TransitionHistogram(StringBuilder b, Summary s)
        {
            var counts = s.speeds.Select(v => s.transition.Values.Count(t => !float.IsNaN(t) && Mathf.Approximately(t, v))).ToList();
            counts.Add(s.transition.Values.Count(float.IsNaN));
            string[] labels = s.speeds.Select(v => F(v, 0)).Concat(new[] { "never" }).ToArray();
            float width = 760, height = 240, left = 48, bottom = 34, top = 12;
            int max = Mathf.Max(1, counts.Max());
            float slot = (width - left - 16) / labels.Length, bar = Mathf.Min(40f, slot * 0.6f), plot = height - top - bottom;
            b.Append($"<svg viewBox=\"0 0 {width} {height}\" width=\"{width}\" height=\"{height}\" role=\"img\" aria-label=\"Cells by transition speed\">");
            for (int g = 0; g <= 4; g++)
            {
                float y = height - bottom - plot * g / 4f;
                b.Append($"<line x1=\"{left}\" x2=\"{width - 16}\" y1=\"{N(y)}\" y2=\"{N(y)}\" stroke=\"var(--grid)\"/><text x=\"{left - 6}\" y=\"{N(y + 4)}\" text-anchor=\"end\">{Mathf.RoundToInt(max * g / 4f)}</text>");
            }
            for (int k = 0; k < labels.Length; k++)
            {
                float h = plot * counts[k] / max, x = left + slot * k + (slot - bar) / 2f;
                string fill = k == labels.Length - 1 ? "var(--axis)" : "var(--s1)";
                if (h > 0) b.Append($"<path d=\"M{N(x)},{N(height - bottom)} v{N(-(h - 4))} q0,-4 4,-4 h{N(bar - 8)} q4,0 4,4 v{N(h - 4)} z\" fill=\"{fill}\"><title>{labels[k]}: {counts[k]} cells</title></path>");
                b.Append($"<text x=\"{N(x + bar / 2)}\" y=\"{height - bottom + 16}\" text-anchor=\"middle\">{labels[k]}</text>");
            }
            b.Append($"<text x=\"{N((left + width) / 2)}\" y=\"{height - 2}\" text-anchor=\"middle\">transition speed (km/h), cells</text></svg>");
        }

        private static void OutcomeMap(StringBuilder b, Summary s, float speed)
        {
            var map = s.bySpeed[speed].ToDictionary(x => (x.angle, x.spray));
            b.Append("<figure><figcaption>").Append(F(speed, 0)).Append(" km/h · ").Append(Pct(Rate(s.bySpeed[speed]))).Append(" hits</figcaption>");
            Grid(b, s, 4f, (a, d) =>
            {
                if (!map.TryGetValue((a, d), out var x)) return ("var(--empty)", "");
                return (x.hit ? "var(--s1)" : "var(--empty)", $"{F(a, 0)}° / {F(d, 0)}°: {x.reason}" + (x.fielder.Length > 0 ? " (" + x.fielder + ")" : ""));
            }, false);
            b.Append("</figure>");
        }

        private static void FieldScatter(StringBuilder b, FieldingCoverage.Run run, Summary s, float speed)
        {
            // Metres shown: x -110..110, y -8..137 at one scale.
            float pad = 8, scale = 1.6f, xSpan = 110f, yMin = -8f, yMax = 137f;
            float width = 2 * xSpan * scale + 2 * pad, height = (yMax - yMin) * scale + 2 * pad;
            Func<float, float> X = x => pad + (x + xSpan) * scale;
            Func<float, float> Y = y => height - pad - (y - yMin) * scale;
            float span = yMax;
            b.Append("<figure><figcaption>").Append(F(speed, 0)).Append(" km/h · <span style=\"color:var(--s1)\">●</span> out · <span style=\"color:var(--s2)\">●</span> hit</figcaption>");
            b.Append($"<svg viewBox=\"0 0 {N(width)} {N(height)}\" width=\"{N(width)}\" height=\"{N(height)}\">");
            // Foul lines.
            float line = span * 1.1f;
            b.Append($"<line x1=\"{N(X(0))}\" y1=\"{N(Y(0))}\" x2=\"{N(X(line * 0.7071f))}\" y2=\"{N(Y(line * 0.7071f))}\" stroke=\"var(--grid)\"/>");
            b.Append($"<line x1=\"{N(X(0))}\" y1=\"{N(Y(0))}\" x2=\"{N(X(-line * 0.7071f))}\" y2=\"{N(Y(line * 0.7071f))}\" stroke=\"var(--grid)\"/>");
            foreach (var x in s.bySpeed[speed])
            {
                string c = x.hit ? "var(--s2)" : "var(--s1)";
                b.Append($"<circle cx=\"{N(X(x.fieldPoint.x))}\" cy=\"{N(Y(x.fieldPoint.y))}\" r=\"2\" fill=\"{c}\" fill-opacity=\"0.55\"><title>{F(x.angle, 0)}° / {F(x.spray, 0)}°: {x.reason} {x.fielder}</title></circle>");
            }
            for (int i = 0; i < FieldingCoverage.Positions.Length; i++)
            {
                Vector3 d = run.fielders[i] - run.home;
                float fx = Vector3.Dot(d, run.right), fy = Vector3.Dot(d, run.centre);
                b.Append($"<circle cx=\"{N(X(fx))}\" cy=\"{N(Y(fy))}\" r=\"6\" fill=\"none\" stroke=\"var(--text-primary)\" stroke-width=\"2\"/><text x=\"{N(X(fx) + 9)}\" y=\"{N(Y(fy) + 4)}\" style=\"fill:var(--text-primary)\">{FieldingCoverage.Positions[i].name}</text>");
            }
            b.Append("</svg></figure>");
        }
    }
}
