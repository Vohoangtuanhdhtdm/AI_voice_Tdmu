import { Alert, Button, Card, Collapse, Descriptions, Empty, Space, Spin, Tag, Typography } from "antd";
import { Link, useParams } from "react-router-dom";
import { ApiError, isUnauthorized } from "../api/client";
import { useConversation } from "../api/conversations";
import type { MessageView, ToolCallView } from "../api/types";
import { formatDateTime } from "../format";
import { kenhLabel, TICKET_LABELS, toolLabel } from "./labels";

function latencyText(l: Record<string, unknown> | null): string | null {
  if (!l) return null;
  if (typeof l.first_token === "number" && typeof l.total === "number") {
    return `Phản hồi đầu: ${l.first_token} ms · Tổng: ${l.total} ms`;
  }
  const parts = Object.entries(l).map(([k, v]) => `${k}: ${String(v)}`);
  return parts.length ? parts.join(" · ") : null;
}

function ToolCalls({ calls }: { calls: ToolCallView[] }) {
  return (
    <Collapse
      size="small"
      items={calls.map((c, i) => ({
        key: i,
        label: c.ket_qua ? `${toolLabel(c.name)} — ${c.ket_qua}` : toolLabel(c.name),
        children: <pre style={{ margin: 0, whiteSpace: "pre-wrap" }}>{JSON.stringify(c.args ?? null, null, 2)}</pre>,
      }))}
    />
  );
}

function Message({ m }: { m: MessageView }) {
  const isUser = m.vaiTro === "user";
  const latency = latencyText(m.latencyMs);
  return (
    <Card
      size="small"
      data-testid="message"
      style={{ maxWidth: 720, alignSelf: isUser ? "flex-end" : "flex-start", width: "100%" }}
      title={
        <Space>
          <span>{isUser ? "Người dùng" : "Trợ lý"}</span>
          <Typography.Text type="secondary">{formatDateTime(m.taoLuc)}</Typography.Text>
          {m.danhGia === 1 && <span aria-label="Đánh giá tốt">👍</span>}
          {m.danhGia === -1 && <span aria-label="Đánh giá xấu">👎</span>}
          {m.coLoi && <Tag color="red">Lỗi</Tag>}
        </Space>
      }
    >
      <Typography.Paragraph style={{ whiteSpace: "pre-wrap", marginBottom: 8 }}>{m.noiDung}</Typography.Paragraph>
      {m.toolCalls && m.toolCalls.length > 0 && <ToolCalls calls={m.toolCalls} />}
      {latency && <Typography.Text type="secondary">{latency}</Typography.Text>}
    </Card>
  );
}

export function ConversationDetailPage() {
  const { id = "" } = useParams();
  const q = useConversation(id);

  if (q.isLoading) return <Spin />;
  if (q.isError) {
    if (isUnauthorized(q.error)) return null;
    const notFound = q.error instanceof ApiError && q.error.status === 404;
    return (
      <Space direction="vertical">
        <Alert
          type="error"
          showIcon
          message={q.error instanceof ApiError ? q.error.title : "Có lỗi xảy ra"}
        />
        <Link to="/hoi-thoai">{notFound ? "Về danh sách hội thoại" : "Quay lại"}</Link>
      </Space>
    );
  }
  const c = q.data!;
  return (
    <Space direction="vertical" size="middle" style={{ width: "100%" }}>
      <Space>
        <Link to="/hoi-thoai">
          <Button size="small">Quay lại</Button>
        </Link>
        <Typography.Title level={3} style={{ margin: 0 }}>
          Chi tiết hội thoại
        </Typography.Title>
      </Space>
      <Descriptions size="small" column={{ xs: 1, md: 2 }} bordered>
        <Descriptions.Item label="Bắt đầu">{formatDateTime(c.batDau)}</Descriptions.Item>
        <Descriptions.Item label="Kênh">{kenhLabel(c.kenhDauTien)}</Descriptions.Item>
        <Descriptions.Item label="Đồng ý giọng nói">{c.dongYGiongNoi ? "Có" : "Không"}</Descriptions.Item>
        <Descriptions.Item label="Thiết bị">{c.userAgent ?? "—"}</Descriptions.Item>
      </Descriptions>
      {c.tickets.length > 0 && (
        <Card size="small" title="Ticket">
          {c.tickets.map((t) => (
            <div key={t.id}>
              <strong>{t.hoTen}</strong> · {TICKET_LABELS[t.trangThai] ?? t.trangThai} · {t.lyDo}
            </div>
          ))}
        </Card>
      )}
      {c.messages.length === 0 ? (
        <Empty description="Chưa có tin nhắn" />
      ) : (
        <Space direction="vertical" style={{ width: "100%" }}>
          {c.messages.map((m) => (
            <Message key={m.id} m={m} />
          ))}
        </Space>
      )}
    </Space>
  );
}
