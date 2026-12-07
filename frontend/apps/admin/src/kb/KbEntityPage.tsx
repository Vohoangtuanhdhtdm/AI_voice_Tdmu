import { useEffect, useMemo, useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { Alert, App, Button, Form, Modal, Popconfirm, Select, Space, Table, Typography } from "antd";
import { ApiError, isUnauthorized } from "../api/client";
import { useKbCreate, useKbDelete, useKbList, useKbUpdate, type KbRow } from "../api/kb";
import type { EntityConfig, RefKind } from "./entityConfig";
import { toFormValues, toRequestBody } from "./formValues";
import { useRefOptions } from "./useRefOptions";
import { KbEntityForm } from "./KbEntityForm";
import { applyApiErrorToForm, unmatchedFieldMessages } from "./formErrors";

const ALL = "all";

export function KbEntityPage({ config }: { config: EntityConfig<KbRow> }) {
  const { slug } = config;
  const { message, modal: dialog } = App.useApp();
  const list = useKbList(slug);
  const create = useKbCreate(slug);
  const update = useKbUpdate(slug);
  const del = useKbDelete(slug);
  const refKinds = useMemo(
    () => [...new Set(config.fields.flatMap((f) => (f.kind === "ref" ? [f.ref] : [])))] as RefKind[],
    [config],
  );
  const refs = useRefOptions(refKinds);
  const [form] = Form.useForm();
  const [modal, setModal] = useState<{ row: KbRow | null; prefill?: Record<string, unknown> } | null>(null);
  const location = useLocation();
  const navigate = useNavigate();
  const [year, setYear] = useState<string | number>(ALL);

  // Dữ liệu điền sẵn (vd. "Tạo FAQ từ câu này") đến qua location.state: mở form thêm mới rồi xóa state
  // để tải lại trang không mở lại form.
  useEffect(() => {
    const prefill = (location.state as { prefill?: Record<string, unknown> } | null)?.prefill;
    if (!prefill || typeof prefill !== "object") return;
    const known = new Set(config.fields.map((f) => f.name));
    const picked = Object.fromEntries(Object.entries(prefill).filter(([k]) => known.has(k)));
    setModal({ row: null, prefill: picked });
    navigate(location.pathname, { replace: true, state: null });
  }, [location.state, location.pathname, config, navigate]);

  const rows = list.data ?? [];
  const years = useMemo(
    () => [...new Set(rows.map((r) => r.nam).filter((n): n is number => typeof n === "number"))].sort((a, b) => b - a),
    [rows],
  );
  const shown = year === ALL ? rows : rows.filter((r) => r.nam === year);

  const close = () => setModal(null);

  const save = async (values: Record<string, unknown>) => {
    const editing = modal?.row ?? null;
    const payload = toRequestBody(config.fields, values);
    try {
      if (editing?.logicalId) {
        const { logicalId, ...rest } = editing;
        await update.mutateAsync({ logicalId, body: { ...rest, ...payload } });
      } else {
        await create.mutateAsync(payload);
      }
      message.success("Đã lưu vào bản nháp");
      close();
    } catch (err) {
      if (isUnauthorized(err)) return;
      const names = config.fields.map((f) => f.name);
      const applied = applyApiErrorToForm(form, err, names);
      const extra = unmatchedFieldMessages(err, names);
      if (applied && extra.length === 0) return;
      const title = err instanceof ApiError ? err.title : "Có lỗi xảy ra";
      message.error([title, ...extra].join(": "));
    }
  };

  const remove = async (row: KbRow) => {
    if (!row.logicalId) return;
    try {
      await del.mutateAsync(row.logicalId);
      message.success("Đã xóa khỏi bản nháp");
    } catch (err) {
      if (isUnauthorized(err)) return;
      if (err instanceof ApiError && err.status === 409) {
        dialog.error({
          title: err.title,
          // vi_VN của antd dùng "OK" cho hộp thoại một nút (justOkText): đặt rõ tiếng Việt.
          okText: "Đồng ý",
          content: (
            <ul>
              {err.thamChieu.map((t) => (
                <li key={t}>{t}</li>
              ))}
            </ul>
          ),
        });
      } else {
        message.error(err instanceof ApiError ? err.title : "Có lỗi xảy ra");
      }
    }
  };

  const columns = [
    ...config.columns.map((c) => ({
      title: c.title,
      key: c.title,
      render: (_: unknown, row: KbRow) => c.render(row, refs.maps),
    })),
    {
      title: "Thao tác",
      key: "actions",
      render: (_: unknown, row: KbRow) => (
        <Space>
          <Button type="link" aria-label={`Sửa ${config.rowLabel(row, refs.maps)}`} onClick={() => setModal({ row })}>
            Sửa
          </Button>
          <Popconfirm
            title="Xóa bản ghi này khỏi bản nháp?"
            okText="Xóa"
            cancelText="Hủy"
            onConfirm={() => remove(row)}
          >
            <Button type="link" danger aria-label={`Xóa ${config.rowLabel(row, refs.maps)}`}>
              Xóa
            </Button>
          </Popconfirm>
        </Space>
      ),
    },
  ];

  return (
    <Space direction="vertical" style={{ width: "100%" }} size="middle">
      <Typography.Title level={3} style={{ margin: 0 }}>
        {config.title}
      </Typography.Title>
      <Alert type="info" showIcon message="Thay đổi chỉ áp dụng cho bản nháp. Vào mục Xuất bản để AI sử dụng." />
      <Space>
        <Button type="primary" onClick={() => setModal({ row: null })}>
          Thêm mới
        </Button>
        {config.yearFilter && (
          <Select
            aria-label="Năm"
            style={{ width: 160 }}
            value={year}
            onChange={setYear}
            options={[{ value: ALL, label: "Tất cả" }, ...years.map((y) => ({ value: y, label: String(y) }))]}
          />
        )}
      </Space>
      {refs.isError && (
        <Alert
          type="error"
          showIcon
          message="Không tải được danh sách tham chiếu (ngành/phương thức/tổ hợp). Vui lòng tải lại trang."
        />
      )}
      {list.error && <Alert type="error" showIcon message="Không tải được dữ liệu" />}
      <Table
        rowKey={(r) => r.logicalId ?? JSON.stringify(r)}
        loading={list.isLoading}
        dataSource={shown}
        columns={columns}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
      />
      <Modal
        open={modal !== null}
        title={modal?.row ? `Sửa: ${config.rowLabel(modal.row, refs.maps)}` : `Thêm mới: ${config.title}`}
        okText="Lưu"
        cancelText="Hủy"
        confirmLoading={create.isPending || update.isPending}
        onOk={() => form.submit()}
        onCancel={close}
        destroyOnHidden
        afterOpenChange={(open) => !open && form.resetFields()}
      >
        {modal && (
          <KbEntityForm
            form={form}
            fields={config.fields}
            initialValues={{ ...toFormValues(config.fields, modal.row), ...modal.prefill }}
            refOptions={refs.options}
            onFinish={save}
          />
        )}
      </Modal>
    </Space>
  );
}
