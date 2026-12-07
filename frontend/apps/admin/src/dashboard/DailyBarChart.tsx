import { theme } from "antd";
import type { DailyCount } from "../api/stats";
import { KENH_LABELS } from "../conversations/labels";

const W = 720;
const H = 240;
const M = { top: 12, right: 12, bottom: 28, left: 36 };
const PLOT_W = W - M.left - M.right;
const PLOT_H = H - M.top - M.bottom;

/** "2027-01-10" → "10/01" */
const dayLabel = (ngay: string) => `${ngay.slice(8, 10)}/${ngay.slice(5, 7)}`;

/** Trần trục Y: số nguyên "đẹp" ≥ max, tối thiểu 1 (không bao giờ chia cho 0). */
function niceMax(max: number): number {
  if (max <= 4) return Math.max(1, max);
  const step = Math.pow(10, Math.floor(Math.log10(max)));
  return Math.ceil(max / step) * step;
}

export function DailyBarChart({ data }: { data: DailyCount[] }) {
  const { token } = theme.useToken();
  const chatColor = token.colorPrimary;
  const liveColor = token.colorWarning;

  const top = niceMax(Math.max(0, ...data.map((d) => d.chat + d.live)));
  const slot = data.length > 0 ? PLOT_W / data.length : PLOT_W;
  const barW = Math.max(1, slot * 0.7);
  const y = (v: number) => M.top + PLOT_H - (v / top) * PLOT_H;
  // Nhãn ngày thưa dần để không chồng lên nhau (~48px mỗi nhãn).
  const every = Math.max(1, Math.ceil(data.length / Math.floor(PLOT_W / 48)));
  const ticks = [0, 0.5, 1].map((f) => Math.round(top * f * 10) / 10).filter((v, i, a) => a.indexOf(v) === i);

  return (
    <div>
      <svg viewBox={`0 0 ${W} ${H}`} width="100%" role="img" aria-label="Hội thoại theo ngày" style={{ display: "block" }}>
        {ticks.map((t) => (
          <g key={t}>
            <line x1={M.left} x2={W - M.right} y1={y(t)} y2={y(t)} stroke={token.colorBorderSecondary} />
            <text x={M.left - 6} y={y(t)} textAnchor="end" dominantBaseline="middle" fontSize={11} fill={token.colorTextSecondary}>
              {t}
            </text>
          </g>
        ))}
        {data.map((d, i) => {
          const x = M.left + i * slot + (slot - barW) / 2;
          const chatH = (d.chat / top) * PLOT_H;
          const liveH = (d.live / top) * PLOT_H;
          return (
            <g key={d.ngay} data-day={d.ngay}>
              <title>{`${dayLabel(d.ngay)}: Chat ${d.chat}, Giọng nói ${d.live}`}</title>
              <rect x={x} y={y(d.chat)} width={barW} height={chatH} fill={chatColor} />
              <rect x={x} y={y(d.chat) - liveH} width={barW} height={liveH} fill={liveColor} />
              {i % every === 0 && (
                <text x={x + barW / 2} y={H - 10} textAnchor="middle" fontSize={11} fill={token.colorTextSecondary}>
                  {dayLabel(d.ngay)}
                </text>
              )}
            </g>
          );
        })}
      </svg>
      <div style={{ display: "flex", gap: 16, justifyContent: "center", fontSize: 13 }}>
        {[
          { label: KENH_LABELS.chat, color: chatColor },
          { label: KENH_LABELS.live, color: liveColor },
        ].map((l) => (
          <span key={l.label} style={{ display: "inline-flex", alignItems: "center", gap: 6 }}>
            <span aria-hidden style={{ width: 12, height: 12, background: l.color, display: "inline-block", borderRadius: 2 }} />
            {l.label}
          </span>
        ))}
      </div>
    </div>
  );
}
