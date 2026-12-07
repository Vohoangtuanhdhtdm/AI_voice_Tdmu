import { Link, useParams } from "react-router-dom";
import { fetchNganh, type DonViHocPhi } from "../api";
import { useAsync } from "./useAsync";
import ErrorRetry from "./ErrorRetry";
import DataSection, { Source } from "./DataSection";

const DON_VI: Record<DonViHocPhi, string> = { TinChi: "tín chỉ", Nam: "năm", HocKy: "học kỳ" };
const fmt = (n: number) => n.toLocaleString("vi-VN");

export default function NganhDetailPage() {
  const { ma = "" } = useParams();
  const [state, retry] = useAsync(`nganh:${ma}`, () => fetchNganh(ma));

  if (state.status === "loading") return <p>Đang tải…</p>;
  if (state.status === "error") return <ErrorRetry onRetry={retry} />;
  if (state.data === null)
    return (
      <section>
        <h1>Không tìm thấy ngành</h1>
        <Link to="/nganh">Quay lại danh sách ngành</Link>
      </section>
    );

  const d = state.data;
  return (
    <section>
      <p>
        <Link to="/nganh">← Danh sách ngành</Link>
      </p>
      <h1>
        {d.nganh.ten} <small>({d.nganh.maNganh})</small>
      </h1>
      {!d.nganh.conTuyen && <span className="badge">Tạm dừng tuyển</span>}
      {d.nganh.donVi && <p className="muted">{d.nganh.donVi}</p>}
      {d.nganh.moTaNgan && <p>{d.nganh.moTaNgan}</p>}
      {d.nam != null && <p className="muted">Số liệu năm {d.nam}</p>}

      <DataSection
        title="Điểm chuẩn"
        rows={d.diemChuan}
        columns={[
          { header: "Phương thức", cell: (r) => r.phuongThucTen },
          { header: "Điểm", cell: (r) => `${r.diem} / ${r.thangDiem}` },
          { header: "Ghi chú", cell: (r) => r.ghiChu ?? "" },
          { header: "Nguồn", cell: (r) => <Source ten={r.nguonTen} url={r.nguonUrl} /> },
        ]}
      />
      <DataSection
        title="Chỉ tiêu"
        rows={d.chiTieu}
        columns={[
          { header: "Phương thức", cell: (r) => r.phuongThucTen ?? "Chung" },
          { header: "Chỉ tiêu", cell: (r) => fmt(r.soLuong) },
          { header: "Nguồn", cell: (r) => <Source ten={r.nguonTen} url={r.nguonUrl} /> },
        ]}
      />
      <DataSection
        title="Học phí"
        rows={d.hocPhi}
        columns={[
          { header: "Mức", cell: (r) => `${fmt(r.muc)} đ / ${DON_VI[r.donVi] ?? r.donVi}` },
          {
            header: "Ghi chú",
            cell: (r) => [r.apDungChung ? "Áp dụng chung" : null, r.ghiChu].filter(Boolean).join(" — "),
          },
          { header: "Nguồn", cell: (r) => <Source ten={r.nguonTen} url={r.nguonUrl} /> },
        ]}
      />
      <DataSection
        title="Tổ hợp xét tuyển"
        rows={d.toHop}
        columns={[
          { header: "Tổ hợp", cell: (r) => r.ma },
          { header: "Môn", cell: (r) => r.cachDoc ?? r.mon.join(", ") },
          { header: "Nguồn", cell: (r) => <Source ten={r.nguonTen} url={r.nguonUrl} /> },
        ]}
      />
    </section>
  );
}
