// Sơ đồ kiến trúc tĩnh (spec mục 3). Màu lấy từ CSS class để dùng được ở cả hai giao diện.
const Box = ({ x, y, w, h, lines }: { x: number; y: number; w: number; h: number; lines: string[] }) => (
  <g>
    <rect x={x} y={y} width={w} height={h} rx={8} className="dg-box" />
    {lines.map((t, i) => (
      <text
        key={t}
        x={x + w / 2}
        y={y + h / 2 + (i - (lines.length - 1) / 2) * 16 + 5}
        textAnchor="middle"
        className={i === 0 ? "dg-title" : "dg-sub"}
      >
        {t}
      </text>
    ))}
  </g>
);

const Arrow = ({ d, label, lx, ly }: { d: string; label?: string; lx?: number; ly?: number }) => (
  <g>
    <path d={d} className="dg-arrow" markerEnd="url(#dg-head)" />
    {label && (
      <text x={lx} y={ly} textAnchor="middle" className="dg-label">
        {label}
      </text>
    )}
  </g>
);

export default function ArchitectureDiagram() {
  return (
    <svg viewBox="0 0 720 400" role="img" aria-label="Sơ đồ kiến trúc" className="diagram">
      <title>Sơ đồ kiến trúc</title>
      <defs>
        <marker id="dg-head" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
          <path d="M0 0 L10 5 L0 10 z" className="dg-head" />
        </marker>
      </defs>
      <Box x={20} y={20} w={200} h={56} lines={["Widget / Showcase", "Chat · Giọng nói"]} />
      <Box x={500} y={20} w={200} h={56} lines={["Admin", "React TS · JWT"]} />
      <Box x={150} y={140} w={420} h={110} lines={["API .NET 8", "KnowledgeBase · Agent · Live · Conversations"]} />
      <Box x={20} y={320} w={230} h={56} lines={["PostgreSQL + pgvector", "Tri thức · hội thoại · embedding"]} />
      <Box x={290} y={320} w={170} h={56} lines={["Gemini Flash", "Chat + function calling"]} />
      <Box x={500} y={320} w={200} h={56} lines={["Gemini Live", "Giọng nói thời gian thực"]} />
      <Arrow d="M120 76 L120 140 L190 140" label="SSE /api/chat · WS /ws/live" lx={235} ly={112} />
      <Arrow d="M600 76 L600 112 L530 112 L530 140" label="REST + JWT" lx={650} ly={100} />
      <Arrow d="M190 250 L190 292 L135 292 L135 320" />
      <Arrow d="M375 250 L375 320" />
      <Arrow d="M530 250 L530 320" label="WebSocket" lx={575} ly={292} />
    </svg>
  );
}
