// CẬP NHẬT: tên thành viên nhóm và giảng viên hướng dẫn là placeholder "(cập nhật)";
// điền tên thật trước khi trình bày.
export const ABOUT = {
  tieuDe:
    "Nghiên cứu ứng dụng AI Agent tương tác bằng giọng nói trong hỗ trợ tư vấn tuyển sinh trên website Trường Đại học Thủ Dầu Một",
  mucTieu: [
    "Hệ quản lý cơ sở tri thức (KB CMS): cán bộ truyền thông tuyển sinh thêm, sửa, xóa và xuất bản thông tin tuyển sinh; đây là nguồn dữ liệu duy nhất mà AI được dùng.",
    "AI Agent trả lời câu hỏi qua hai kênh: chat văn bản (Gemini Flash với function calling) và giọng nói thời gian thực (Gemini Live), dùng chung một bộ tool và một system prompt.",
    "Widget nhúng vào website và trang showcase để trình bày đề tài.",
    "Bộ đánh giá offline đo độ chính xác, tỉ lệ gọi tool, WER, độ trễ và SUS.",
  ],
  congNghe: [
    { ten: "ASP.NET Core 8 Web API", vaiTro: "Backend dạng modular monolith: KnowledgeBase, Agent, Live, Conversations" },
    { ten: "React + TypeScript (Vite)", vaiTro: "Trang quản trị, trang showcase và widget nhúng" },
    { ten: "PostgreSQL + pgvector", vaiTro: "Lưu cơ sở tri thức, hội thoại và vector embedding cho RAG" },
    { ten: "Gemini Flash", vaiTro: "Mô hình cho kênh chat văn bản, gọi tool qua function calling" },
    { ten: "Gemini Live", vaiTro: "Mô hình cho kênh giọng nói thời gian thực qua WebSocket" },
    { ten: "Python (eval/)", vaiTro: "Bộ đánh giá offline: chấm điểm, WER, độ trễ" },
  ],
  nhom: [
    { ten: "(cập nhật)", vaiTro: "Thành viên" },
    { ten: "(cập nhật)", vaiTro: "Thành viên" },
  ],
  gvhd: "(cập nhật)",
};
