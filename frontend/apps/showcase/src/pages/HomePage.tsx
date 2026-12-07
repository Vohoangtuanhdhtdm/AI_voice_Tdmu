import { Link } from "react-router-dom";

export default function HomePage() {
  return (
    <section>
      <h1>Tuyển sinh Đại học Thủ Dầu Một</h1>
      <p>
        Trang mô phỏng thông tin tuyển sinh. Bạn có thể xem điểm chuẩn, chỉ tiêu, học phí các ngành, hoặc hỏi trợ lý ở góc phải màn hình.
      </p>
      <p>
        <Link className="btn" to="/nganh">
          Xem danh sách ngành
        </Link>
      </p>
    </section>
  );
}
