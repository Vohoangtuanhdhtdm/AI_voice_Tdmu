import ArchitectureDiagram from "../components/ArchitectureDiagram";
import { ABOUT } from "../content";

export default function AboutPage() {
  return (
    <section>
      <h1>{ABOUT.tieuDe}</h1>
      <p className="muted">Đề tài NCKH sinh viên 2026–2027, loại hình Ứng dụng.</p>

      <h2>Mục tiêu</h2>
      <ol>
        {ABOUT.mucTieu.map((m) => (
          <li key={m}>{m}</li>
        ))}
      </ol>

      <h2>Kiến trúc hệ thống</h2>
      <ArchitectureDiagram />

      <h2>Công nghệ</h2>
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Công nghệ</th>
              <th>Vai trò</th>
            </tr>
          </thead>
          <tbody>
            {ABOUT.congNghe.map((c) => (
              <tr key={c.ten}>
                <td>{c.ten}</td>
                <td>{c.vaiTro}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2>Nhóm thực hiện</h2>
      <ul>
        {ABOUT.nhom.map((n, i) => (
          <li key={i}>
            {n.ten} — {n.vaiTro}
          </li>
        ))}
      </ul>
      <p>Giảng viên hướng dẫn: {ABOUT.gvhd}</p>
    </section>
  );
}
