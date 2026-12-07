import { devices, expect, test, type Page } from "@playwright/test";

// Trang ở :4174, API mặc định ở :5110 nên request là cross-origin: trả kèm header CORS.
const API = "http://localhost:5110";
const CORS = {
  "Access-Control-Allow-Origin": "http://localhost:4174",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type",
};
const FOOTER = "Bản demo đề tài NCKH sinh viên, không phải website chính thức";

const cntt = {
  maNganh: "7480201",
  ten: "Công nghệ thông tin",
  donVi: "Khoa CNTT",
  moTaNgan: "Ngành CNTT",
  conTuyen: true,
};
const keToan = { maNganh: "7340301", ten: "Kế toán", donVi: null, moTaNgan: null, conTuyen: true };
const detail = {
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

async function mockApi(page: Page): Promise<void> {
  // Mọi API (kể cả những gì widget có thể gọi) đều bị chặn, không request nào ra mạng.
  await page.route(`${API}/api/**`, async (route) => {
    const req = route.request();
    if (req.method() === "OPTIONS") {
      await route.fulfill({ status: 204, headers: CORS });
      return;
    }
    const path = new URL(req.url()).pathname;
    const json = (body: unknown) =>
      route.fulfill({ status: 200, headers: { ...CORS, "Content-Type": "application/json" }, body: JSON.stringify(body) });
    if (path === "/api/public/nganh") return json([cntt, keToan]);
    if (path === `/api/public/nganh/${cntt.maNganh}`) return json(detail);
    await route.fulfill({ status: 204, headers: CORS });
  });
}

test("browse majors and open widget", async ({ page }) => {
  await mockApi(page);
  await page.goto("/");
  await page.getByRole("link", { name: "Xem danh sách ngành" }).click();

  await page.getByLabel("Tìm ngành").fill("cong nghe");
  await expect(page.getByRole("link", { name: /Kế toán/ })).toHaveCount(0);
  await page.getByRole("link", { name: /Công nghệ thông tin/ }).click();

  await expect(page.getByRole("heading", { name: "Điểm chuẩn" })).toBeVisible();
  await expect(page.getByRole("cell", { name: "24.5 / 30" })).toBeVisible();
  await expect(page.getByRole("contentinfo")).toHaveText(FOOTER);

  const widget = page.locator("#tdmu-advisor-root");
  await widget.getByRole("button", { name: "Mở trợ lý tuyển sinh" }).click();
  await expect(widget.getByRole("dialog", { name: "Trợ lý tuyển sinh TDMU" })).toBeVisible();
});

test("results page empty state", async ({ page }) => {
  await mockApi(page);
  await page.route("**/results/index.json", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: "[]" }),
  );
  await page.goto("/ket-qua");
  await expect(page.getByText("Chưa có kết quả đánh giá")).toBeVisible();
});

test("mobile viewport", async ({ browser }) => {
  const context = await browser.newContext({ ...devices["iPhone 13"], baseURL: "http://localhost:4174" });
  try {
    const page = await context.newPage();
    await mockApi(page);
    await page.goto(`/nganh/${cntt.maNganh}`);
    await expect(page.getByRole("heading", { name: "Điểm chuẩn" })).toBeVisible();
    const fits = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
    expect(fits).toBe(true);
  } finally {
    await context.close();
  }
});
