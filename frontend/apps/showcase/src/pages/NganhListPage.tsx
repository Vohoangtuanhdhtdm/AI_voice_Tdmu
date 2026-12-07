import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { fetchNganhList } from "../api";
import { useAsync } from "./useAsync";

const fold = (s: string) =>
  s.normalize("NFD").replace(/[̀-ͯ]/g, "").replace(/đ/g, "d").replace(/Đ/g, "D").toLowerCase();

export default function NganhListPage() {
  const [state, retry] = useAsync(fetchNganhList, []);
  const [q, setQ] = useState("");
  const list = state.status === "ok" ? state.data : [];
  const shown = useMemo(() => {
    const k = fold(q.trim());
    return k ? list.filter((n) => fold(n.ten).includes(k) || fold(n.maNganh).includes(k)) : list;
  }, [list, q]);

  return (
    <section>
      <h1>Ngành đào tạo</h1>
      {state.status === "loading" && <p>Đang tải…</p>}
      {state.status === "error" && (
        <div role="alert">
          <p>Không tải được dữ liệu. Vui lòng thử lại.</p>
          <button type="button" onClick={retry}>
            Thử lại
          </button>
        </div>
      )}
      {state.status === "ok" && list.length === 0 && <p>Chưa có dữ liệu ngành</p>}
      {state.status === "ok" && list.length > 0 && (
        <>
          <label className="search">
            Tìm ngành
            <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Tên hoặc mã ngành" />
          </label>
          {shown.length === 0 && <p>Không có ngành phù hợp.</p>}
          <ul className="nganh-list">
            {shown.map((n) => (
              <li key={n.maNganh}>
                <Link to={`/nganh/${n.maNganh}`}>
                  <span>{n.ten}</span> <small>({n.maNganh})</small>
                </Link>
                {!n.conTuyen && <span className="badge">Tạm dừng tuyển</span>}
                {n.moTaNgan && <p className="muted">{n.moTaNgan}</p>}
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}
