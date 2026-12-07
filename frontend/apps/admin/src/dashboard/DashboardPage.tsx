import { useState } from "react";
import { Alert, Card, Col, DatePicker, Row, Space, Statistic, Table, Typography } from "antd";
import { Link } from "react-router-dom";
import type { Dayjs } from "dayjs";
import { ApiError, isUnauthorized } from "../api/client";
import { formatRate, useStats, type Stats } from "../api/stats";
import { toolLabel } from "../conversations/labels";
import { formatDateTime } from "../format";
import { DailyBarChart } from "./DailyBarChart";

const oneDecimal = (n: number) => String(Math.round(n * 10) / 10);

export function DashboardPage() {
  const [range, setRange] = useState<{ tu?: string; den?: string }>({});
  const q = useStats(range.tu, range.den);
  const s = q.data;

  return (
    <Space direction="vertical" size="middle" style={{ width: "100%" }}>
      <Typography.Title level={3} style={{ margin: 0 }}>
        Dashboard
      </Typography.Title>
      <DatePicker.RangePicker
        format="DD/MM/YYYY"
        onChange={(v: null | (Dayjs | null)[]) =>
          setRange({ tu: v?.[0]?.format("YYYY-MM-DD"), den: v?.[1]?.format("YYYY-MM-DD") })
        }
      />
      {q.isError && !isUnauthorized(q.error) && (
        <Alert type="error" showIcon message={q.error instanceof ApiError ? q.error.title : "Có lỗi xảy ra"} />
      )}
      <Row gutter={[16, 16]}>
        <Col xs={12} md={6}>
          <Card loading={q.isLoading}>
            <Statistic title="Tổng hội thoại" value={s?.tongHoiThoai ?? 0} />
          </Card>
        </Col>
        <Col xs={12} md={6}>
          <Card loading={q.isLoading}>
            <Statistic title="Tỉ lệ chuyển cán bộ" value={formatRate(s?.tyLeChuyenCanBo)} />
          </Card>
        </Col>
        <Col xs={12} md={6}>
          <Card loading={q.isLoading}>
            <Statistic title="Tỉ lệ 👎" value={formatRate(s?.tyLeDanhGiaXau)} />
          </Card>
        </Col>
        <Col xs={12} md={6}>
          <Card loading={q.isLoading}>
            <Statistic
              title="Phút Live hôm nay"
              value={s ? `${oneDecimal(s.phutLiveHomNay)} / ${oneDecimal(s.nganSachPhutNgay)}` : "—"}
            />
          </Card>
        </Col>
      </Row>
      <Card title="Hội thoại theo ngày" loading={q.isLoading}>
        <DailyBarChart data={s?.hoiThoaiTheoNgay ?? []} />
      </Card>
      <Row gutter={[16, 16]}>
        <Col xs={24} lg={10}>
          <Card title="Chủ đề hay hỏi">
            <Table<Stats["chuDeHayHoi"][number]>
              size="small"
              rowKey="tool"
              loading={q.isLoading}
              pagination={false}
              dataSource={s?.chuDeHayHoi ?? []}
              columns={[
                { title: "Chủ đề", key: "tool", render: (_, r) => toolLabel(r.tool) },
                { title: "Số lần", dataIndex: "soLan", key: "soLan", align: "right" },
              ]}
            />
          </Card>
        </Col>
        <Col xs={24} lg={14}>
          <Card title="Câu chưa trả lời được">
            <Table<Stats["cauChuaTraLoiDuoc"][number]>
              size="small"
              rowKey={(r) => `${r.conversationId}|${r.taoLuc}|${r.cauHoi}`}
              loading={q.isLoading}
              pagination={false}
              dataSource={s?.cauChuaTraLoiDuoc ?? []}
              columns={[
                {
                  title: "Câu hỏi",
                  key: "cauHoi",
                  render: (_, r) => <Link to={`/hoi-thoai/${r.conversationId}`}>{r.cauHoi}</Link>,
                },
                { title: "Lúc", key: "taoLuc", render: (_, r) => formatDateTime(r.taoLuc) },
              ]}
            />
          </Card>
        </Col>
      </Row>
    </Space>
  );
}
