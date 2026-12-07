import { Link, useParams } from "react-router-dom";
import { fetchNganh, type DonViHocPhi } from "../api";
import { useAsync } from "./useAsync";

const DON_VI: Record<DonViHocPhi, string> = { TinChi: "tín chỉ", Nam: "năm", HocKy: "học kỳ" };
const fmt = (n: number) => n.toLocaleString("vi-VN");

function Source({ ten, url }: { ten: string | null; url: string | null }) {
  if (!url) return <>{ten ?? "—"}</>;
  return (
    <a href={url} target="_blank" rel="noopener noreferrer">
      {ten ?? url}
    </a>
  );
}

export default function NganhDetailPage() {
  const { ma = "" } = useParams();
  const [state, retry] = useAsync(() => fetchNganh(ma), [ma]);

  if (state.status === "loading") return <p>Đang tải…</p>;
  if (state.status === "error")
    return (
      <div role="alert">
        <p>Không tải được dữ liệu. Vui lòng thử lại.</p>
        <button type="button" onClick={retry}>
          Thử lại
        </button>
      </div>
    );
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

      <h2>Điểm chuẩn</h2>
      {d.diemChuan.length === 0 ? (
        <p>Chưa có dữ liệu.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Phương thức</th>
                <th>Điểm</th>
                <th>Ghi chú</th>
                <th>Nguồn</th>
              </tr>
            </thead>
            <tbody>
              {d.diemChuan.map((r, i) => (
                <tr key={i}>
                  <td>{r.phuongThucTen}</td>
                  <td>{`${r.diem} / ${r.thangDiem}`}</td>
                  <td>{r.ghiChu ?? ""}</td>
                  <td>
                    <Source ten={r.nguonTen} url={r.nguonUrl} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <h2>Chỉ tiêu</h2>
      {d.chiTieu.length === 0 ? (
        <p>Chưa có dữ liệu.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Phương thức</th>
                <th>Chỉ tiêu</th>
                <th>Nguồn</th>
              </tr>
            </thead>
            <tbody>
              {d.chiTieu.map((r, i) => (
                <tr key={i}>
                  <td>{r.phuongThucTen ?? "Chung"}</td>
                  <td>{fmt(r.soLuong)}</td>
                  <td>
                    <Source ten={r.nguonTen} url={r.nguonUrl} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <h2>Học phí</h2>
      {d.hocPhi.length === 0 ? (
        <p>Chưa có dữ liệu.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Mức</th>
                <th>Ghi chú</th>
                <th>Nguồn</th>
              </tr>
            </thead>
            <tbody>
              {d.hocPhi.map((r, i) => (
                <tr key={i}>
                  <td>{`${fmt(r.muc)} đ / ${DON_VI[r.donVi] ?? r.donVi}`}</td>
                  <td>{[r.apDungChung ? "Áp dụng chung" : null, r.ghiChu].filter(Boolean).join(" — ")}</td>
                  <td>
                    <Source ten={r.nguonTen} url={r.nguonUrl} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <h2>Tổ hợp xét tuyển</h2>
      {d.toHop.length === 0 ? (
        <p>Chưa có dữ liệu.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Tổ hợp</th>
                <th>Môn</th>
                <th>Nguồn</th>
              </tr>
            </thead>
            <tbody>
              {d.toHop.map((r) => (
                <tr key={r.ma}>
                  <td>{r.ma}</td>
                  <td>{r.cachDoc ?? r.mon.join(", ")}</td>
                  <td>
                    <Source ten={r.nguonTen} url={r.nguonUrl} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
