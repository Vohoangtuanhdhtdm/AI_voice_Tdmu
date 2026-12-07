import { useState } from "react";
import { Alert, Checkbox, DatePicker, Select, Space, Table, Tag, Typography } from "antd";
import { useNavigate } from "react-router-dom";
import type { Dayjs } from "dayjs";
import { ApiError, isUnauthorized } from "../api/client";
import { useConversations, type ConversationFilter } from "../api/conversations";
import type { ConversationListItem } from "../api/types";
import { formatDateTime } from "../format";
import { KENH_LABELS, kenhLabel } from "./labels";

const PAGE_SIZE = 20;

export function ConversationsPage() {
  const navigate = useNavigate();
  const [filter, setFilter] = useState<ConversationFilter>({});
  const [page, setPage] = useState(1);
  const q = useConversations(filter, page, PAGE_SIZE);

  const change = (patch: Partial<ConversationFilter>) => {
    setFilter((f) => ({ ...f, ...patch }));
    setPage(1);
  };

  const columns = [
    { title: "Bắt đầu", key: "batDau", render: (_: unknown, c: ConversationListItem) => formatDateTime(c.batDau) },
    { title: "Kênh", key: "kenh", render: (_: unknown, c: ConversationListItem) => kenhLabel(c.kenhDauTien) },
    { title: "Số tin", dataIndex: "soTin", key: "soTin" },
    {
      title: "Câu hỏi đầu",
      key: "cauHoiDau",
      render: (_: unknown, c: ConversationListItem) =>
        c.cauHoiDau ?? <Typography.Text type="secondary">(không có câu hỏi)</Typography.Text>,
    },
    {
      title: "Dấu hiệu",
      key: "tags",
      render: (_: unknown, c: ConversationListItem) => (
        <Space size={4}>
          {c.coDanhGiaXau && <Tag color="red">👎</Tag>}
          {c.coKhongTimThay && <Tag color="orange">Không tìm thấy</Tag>}
          {c.coTicket && <Tag color="blue">Ticket</Tag>}
        </Space>
      ),
    },
  ];

  return (
    <Space direction="vertical" size="middle" style={{ width: "100%" }}>
      <Typography.Title level={3} style={{ margin: 0 }}>
        Hội thoại
      </Typography.Title>
      <Space wrap>
        <DatePicker.RangePicker
          format="DD/MM/YYYY"
          onChange={(v: null | (Dayjs | null)[]) =>
            change({ tu: v?.[0]?.format("YYYY-MM-DD"), den: v?.[1]?.format("YYYY-MM-DD") })
          }
        />
        <Select
          allowClear
          placeholder="Kênh"
          aria-label="Kênh"
          style={{ width: 160 }}
          value={filter.kenh}
          onChange={(v: "chat" | "live" | undefined) => change({ kenh: v })}
          options={Object.entries(KENH_LABELS).map(([value, label]) => ({ value, label }))}
        />
        <Checkbox checked={!!filter.danhGiaXau} onChange={(e) => change({ danhGiaXau: e.target.checked || undefined })}>
          Có 👎
        </Checkbox>
        <Checkbox
          checked={!!filter.khongTimThay}
          onChange={(e) => change({ khongTimThay: e.target.checked || undefined })}
        >
          Có câu không tìm thấy
        </Checkbox>
      </Space>
      {q.isError && !isUnauthorized(q.error) && (
        <Alert type="error" showIcon message={q.error instanceof ApiError ? q.error.title : "Có lỗi xảy ra"} />
      )}
      <Table<ConversationListItem>
        size="small"
        rowKey="id"
        loading={q.isLoading}
        columns={columns}
        dataSource={q.data?.items ?? []}
        scroll={{ x: true }}
        onRow={(c) => ({ onClick: () => navigate(`/hoi-thoai/${c.id}`), style: { cursor: "pointer" } })}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: q.data?.total ?? 0,
          showSizeChanger: false,
          onChange: setPage,
        }}
      />
    </Space>
  );
}
