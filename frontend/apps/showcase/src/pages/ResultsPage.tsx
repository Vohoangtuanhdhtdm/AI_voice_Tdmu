import { formatNgay, loadResults, METRICS, type EvalResult } from "../results";
import ErrorRetry from "./ErrorRetry";
import { useAsync } from "./useAsync";

const TARGETS = [
  { ms: 2000, label: "Mục tiêu p50: 2000 ms" },
  { ms: 3500, label: "Mục tiêu p95: 3500 ms" },
];

function LatencyChart({ results }: { results: EvalResult[] }) {
  const W = 640;
  const H = 320;
  const L = 56;
  const R = 16;
  const T = 24;
  const B = 72;
  const plotH = H - T - B;
  const maxVal = Math.max(4000, ...results.flatMap((r) => [r.chiSo.latencyP50Ms ?? 0, r.chiSo.latencyP95Ms ?? 0]));
  const y = (v: number) => T + plotH * (1 - v / maxVal);
  const groupW = (W - L - R) / results.length;
  const barW = Math.min(36, groupW / 3);
  const series = [
    { key: "latencyP50Ms" as const, name: "p50", cls: "bar-p50" },
    { key: "latencyP95Ms" as const, name: "p95", cls: "bar-p95" },
  ];
  return (
    <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Độ trễ p50 và p95 theo cấu hình" className="chart">
      <title>Độ trễ p50 và p95 theo cấu hình (ms)</title>
      <line x1={L} y1={T + plotH} x2={W - R} y2={T + plotH} className="ch-axis" />
      <line x1={L} y1={T} x2={L} y2={T + plotH} className="ch-axis" />
      {[0, 1000, 2000, 3000, 4000].filter((t) => t <= maxVal).map((t) => (
        <text key={t} x={L - 6} y={y(t) + 4} textAnchor="end" className="ch-tick">
          {t}
        </text>
      ))}
      {results.map((r, i) => {
        const cx = L + groupW * (i + 0.5);
        return (
          <g key={`${r.ngay}_${r.cauHinh}_${i}`}>
            {series.map((s, j) => {
              const v = r.chiSo[s.key];
              if (v === undefined) return null;
              const x = cx + (j === 0 ? -barW - 2 : 2);
              return (
                <g key={s.key}>
                  <rect x={x} y={y(v)} width={barW} height={T + plotH - y(v)} className={s.cls}>
                    <title>{`${r.cauHinh} (${formatNgay(r.ngay)}) — ${s.name}: ${Math.round(v)} ms`}</title>
                  </rect>
                  <text x={x + barW / 2} y={y(v) - 4} textAnchor="middle" className="ch-val">
                    {Math.round(v)}
                  </text>
                </g>
              );
            })}
            <text x={cx} y={T + plotH + 18} textAnchor="middle" className="ch-tick">
              {r.cauHinh}
            </text>
            <text x={cx} y={T + plotH + 32} textAnchor="middle" className="ch-tick">
              {formatNgay(r.ngay)}
            </text>
          </g>
        );
      })}
      {TARGETS.map((t) => (
        <g key={t.ms}>
          <line x1={L} y1={y(t.ms)} x2={W - R} y2={y(t.ms)} className="ch-target" />
          <text x={W - R} y={y(t.ms) - 4} textAnchor="end" className="ch-target-label">
            {t.label}
          </text>
        </g>
      ))}
      <g transform={`translate(${L}, ${H - 14})`}>
        <rect width={12} height={12} className="bar-p50" />
        <text x={18} y={11} className="ch-tick">p50</text>
        <rect x={60} width={12} height={12} className="bar-p95" />
        <text x={78} y={11} className="ch-tick">p95</text>
      </g>
    </svg>
  );
}

export default function ResultsPage() {
  const [state, retry] = useAsync("results", () => loadResults());
  return (
    <section>
      <h1>Kết quả đánh giá</h1>
      {state.status === "loading" && <p>Đang tải…</p>}
      {state.status === "error" && <ErrorRetry onRetry={retry} />}
      {state.status === "ok" && state.data.length === 0 && (
        <p>Chưa có kết quả đánh giá. Kết quả sẽ được cập nhật sau đợt thực nghiệm.</p>
      )}
      {state.status === "ok" && state.data.length > 0 && (
        <>
          <div className="table-wrap">
            <table>
              <caption className="muted">Mỗi cột là một cấu hình; "Đạt" nghĩa là đạt mục tiêu của đề tài.</caption>
              <thead>
                <tr>
                  <th>Chỉ số</th>
                  <th>Mục tiêu</th>
                  {state.data.map((r, i) => (
                    <th key={`${r.ngay}_${r.cauHinh}_${i}`} title={r.moTa}>
                      {r.cauHinh}
                      <br />
                      <small className="muted">{formatNgay(r.ngay)}</small>
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {METRICS.map((m) => (
                  <tr key={m.key}>
                    <th scope="row">{m.label}</th>
                    <td>{m.target}</td>
                    {state.data.map((r, i) => {
                      const v = r.chiSo[m.key];
                      return (
                        <td key={i}>
                          {v === undefined ? (
                            "—"
                          ) : (
                            <>
                              {m.format(v)}
                              {m.dat(v) && <span className="badge-ok">Đạt</span>}
                            </>
                          )}
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <h2>Độ trễ theo cấu hình</h2>
          <LatencyChart results={state.data} />
        </>
      )}
    </section>
  );
}
