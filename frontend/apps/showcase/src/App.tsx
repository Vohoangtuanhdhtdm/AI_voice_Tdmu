import { Link, Route, Routes } from "react-router-dom";
import SiteLayout from "./layout/SiteLayout";
import HomePage from "./pages/HomePage";
import NganhListPage from "./pages/NganhListPage";
import NganhDetailPage from "./pages/NganhDetailPage";
import AboutPage from "./pages/AboutPage";
import ResultsPage from "./pages/ResultsPage";

function NotFound() {
  return (
    <section>
      <h1>Không tìm thấy trang</h1>
      <Link to="/">Về trang chủ</Link>
    </section>
  );
}

export default function App() {
  return (
    <Routes>
      <Route element={<SiteLayout />}>
        <Route index element={<HomePage />} />
        <Route path="nganh" element={<NganhListPage />} />
        <Route path="nganh/:ma" element={<NganhDetailPage />} />
        <Route path="gioi-thieu" element={<AboutPage />} />
        <Route path="ket-qua" element={<ResultsPage />} />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  );
}
