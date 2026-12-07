import { NavLink, Outlet } from "react-router-dom";
import WidgetEmbed from "./WidgetEmbed";

export default function SiteLayout() {
  return (
    <div className="site">
      <header className="site-header">
        <NavLink to="/" className="brand">
          Tuyển sinh TDMU
        </NavLink>
        <nav className="site-nav" aria-label="Menu chính">
          <NavLink to="/nganh">Ngành đào tạo</NavLink>
          <NavLink to="/gioi-thieu">Giới thiệu</NavLink>
          <NavLink to="/ket-qua">Kết quả đánh giá</NavLink>
        </nav>
      </header>
      <main className="site-main">
        <Outlet />
      </main>
      <footer className="site-footer">Bản demo đề tài NCKH sinh viên, không phải website chính thức</footer>
      <WidgetEmbed />
    </div>
  );
}
