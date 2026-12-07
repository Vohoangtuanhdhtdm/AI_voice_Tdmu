import { useState } from "react";
import { Alert, App, Select, Space, Table, Typography } from "antd";
import { Link } from "react-router-dom";
import { ApiError, isUnauthorized } from "../api/client";
import { TICKET_PAGE_SIZE, useSetTicketStatus, useTickets } from "../api/tickets";
import type { TicketStatus, TicketView } from "../api/types";
import { TICKET_STATUS_LABELS } from "../conversations/labels";
import { formatDateTime } from "../format";

const statusOptions = Object.entries(TICKET_STATUS_LABELS).map(([value, label]) => ({ value, label }));

export function TicketsPage() {
  const { message } = App.useApp();
  const [status, setStatus] = useState<TicketStatus | undefined>();
  const [page, setPage] = useState(1);
  const q = useTickets(status, page);
  const setTicketStatus = useSetTicketStatus();

  const change = async (id: string, trangThai: TicketStatus) => {
    try {
      await setTicketStatus.mutateAsync({ id, trangThai });
      message.success("Đã cập nhật trạng thái");
    } catch (err) {
      if (isUnauthorized(err)) return;
      message.error(err instanceof ApiError ? err.title : "Có lỗi xảy ra");
    }
  };

  const columns = [
    { title: "Thời gian", key: "taoLuc", render: (_: unknown, t: TicketView) => formatDateTime(t.taoLuc) },
    { title: "Họ tên", dataIndex: "hoTen", key: "hoTen" },
    { title: "Liên hệ", dataIndex: "lienHe", key: "lienHe" },
    { title: "Lý do", dataIndex: "lyDo", key: "lyDo" },
    {
      title: "Trạng thái",
      key: "trangThai",
      render: (_: unknown, t: TicketView) => (
        <Select
          aria-label={`Trạng thái của ${t.hoTen}`}
          style={{ width: 140 }}
          value={t.trangThai as TicketStatus}
          options={statusOptions}
          loading={setTicketStatus.isPending && setTicketStatus.variables?.id === t.id}
          onChange={(v: TicketStatus) => change(t.id, v)}
        />
      ),
    },
    {
      title: "Hội thoại",
      key: "conv",
      render: (_: unknown, t: TicketView) =>
        t.conversationId ? <Link to={`/hoi-thoai/${t.conversationId}`}>Xem hội thoại</Link> : null,
    },
  ];

  return (
    <Space direction="vertical" size="middle" style={{ width: "100%" }}>
      <Typography.Title level={3} style={{ margin: 0 }}>
        Ticket
      </Typography.Title>
      <Select
        allowClear
        placeholder="Trạng thái"
        aria-label="Trạng thái"
        style={{ width: 180 }}
        value={status}
        onChange={(v: TicketStatus | undefined) => {
          setStatus(v);
          setPage(1);
        }}
        options={statusOptions}
      />
      {q.isError && !isUnauthorized(q.error) && (
        <Alert type="error" showIcon message={q.error instanceof ApiError ? q.error.title : "Có lỗi xảy ra"} />
      )}
      <Table<TicketView>
        size="small"
        rowKey="id"
        loading={q.isLoading}
        columns={columns}
        dataSource={q.data?.items ?? []}
        scroll={{ x: true }}
        pagination={{
          current: page,
          pageSize: TICKET_PAGE_SIZE,
          total: q.data?.total ?? 0,
          showSizeChanger: false,
          onChange: setPage,
        }}
      />
    </Space>
  );
}
