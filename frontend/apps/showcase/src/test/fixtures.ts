import type { NganhDetailView, NganhView } from "../api";

export const API = "http://localhost:5110";

export const cntt: NganhView = {
  maNganh: "7480201",
  ten: "Công nghệ thông tin",
  donVi: "Khoa CNTT",
  moTaNgan: "Ngành CNTT",
  conTuyen: true,
};
export const keToan: NganhView = {
  maNganh: "7340301",
  ten: "Kế toán",
  donVi: null,
  moTaNgan: null,
  conTuyen: true,
};

export const detail: NganhDetailView = {
  nganh: cntt,
  nam: 2025,
  toHop: [{ ma: "A00", mon: ["Toán", "Lý", "Hóa"], cachDoc: null, nguonTen: null, nguonUrl: null }],
  diemChuan: [
    { phuongThucMa: "THPT", phuongThucTen: "Xét điểm thi THPT", thangDiem: 30, diem: 24.5, ghiChu: null, nguonTen: null, nguonUrl: null },
  ],
  chiTieu: [{ phuongThucTen: "Xét điểm thi THPT", soLuong: 120, nguonTen: null, nguonUrl: null }],
  hocPhi: [
    { muc: 1500000, donVi: "TinChi", ghiChu: null, apDungChung: false, nguonTen: "Thông báo học phí", nguonUrl: "https://tdmu.edu.vn/hoc-phi" },
  ],
};
