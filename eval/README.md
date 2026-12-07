# eval: bộ đánh giá trợ lý tuyển sinh TDMU

Bộ công cụ đo chất lượng trợ lý (chat và Live) và ghi kết quả vào `results/<ngay>_<cauHinh>.json` cho trang showcase và Chương 3. Kế hoạch này chỉ cung cấp công cụ, mẫu và trình kiểm tra; việc thu thập câu hỏi, audio và phiếu người dùng do nhóm làm tay.

> **Không chạy eval vào máy chủ production.** Eval tạo hội thoại và ticket thật (`chuyen_tiep_can_bo`) và tiêu ngân sách phút Live. Chạy backend cục bộ hoặc staging; nếu cần thì nới `RateLimit__ChatPermitsPerMinute` trên máy chủ đó.

## Cài đặt

```bash
cd eval
python3 -m venv .venv
.venv/bin/pip install -r requirements.txt        # chạy các script
.venv/bin/pip install -r requirements-dev.txt    # thêm pytest để chạy test
.venv/bin/pytest
```

Tạo `eval/.env` (đã có trong `.gitignore`, **không commit**; mẫu ở `.env.example`):

| Biến | Dùng cho |
|---|---|
| `GEMINI_API_KEY` | giám khảo LLM (`judge.py llm`) |
| `EVAL_JUDGE_MODEL` | model giám khảo; bỏ trống thì dùng mặc định của `judge.py`, hoặc đặt bằng `--model` |
| `EVAL_ADMIN_EMAIL`, `EVAL_ADMIN_PASSWORD` | tài khoản admin để runner đọc `GET /api/admin/danh-gia/cau-hinh` |

Khi đặt `EVAL_ADMIN_*`, `run_text.py` và `run_voice.py` ghi cấu hình đang chạy của máy chủ (retrieval mode, tool bật, model chat/Live...) vào phần đầu (meta) của file thô trong `runs/`. `score.py` chép nó vào `chiTiet.cauHinhMayChu` và từ chối trộn các file có cấu hình máy chủ khác nhau. Nên đặt để kết quả tự ghi lại điều kiện đo.

## Định dạng dữ liệu

### questions.jsonl

Mỗi dòng một câu:

```json
{"id":"q001","chu_de":"diem_chuan","loai":"so_lieu","cau_hoi":"...","dap_an":"...","so_lieu":["21,5"],"tool_mong_doi":["tra_diem_chuan"],"nguon":"...","hoi_quy":true}
```

- `loai`: `so_lieu`, `thong_tin`, `khau_ngu`, `khong_co_du_lieu`, `ngoai_pham_vi`, `chuyen_can_bo`.
- `khong_co_du_lieu` và `ngoai_pham_vi` là câu phải từ chối: `tool_mong_doi` phải rỗng.
- `tool_mong_doi`: tên tool của backend (`tra_lich_tuyen_sinh`, `chuyen_tiep_can_bo`, `tra_diem_chuan`, `tra_to_hop`, `tim_nganh`, `tra_hoc_phi`, `tim_kiem_tri_thuc`, `tra_chi_tieu`).
- `hoi_quy: true` đánh dấu bộ hồi quy (khoảng 50 câu, trong khoảng 40–60).
- File hiện có là **dữ liệu mẫu** (`nguon` ghi "DỮ LIỆU MẪU – thay bằng nguồn thật"), số liệu lấy từ dữ liệu mẫu của hệ thống, không phải số liệu tuyển sinh thật. Nhóm cần thay bằng câu hỏi và nguồn thật.

### audio/manifest.jsonl

Xem `audio/README.md`.

## Kiểm tra dữ liệu

```bash
.venv/bin/python validate.py            # lỗi định dạng thì exit 1; còn thiếu độ phủ chỉ in ra
.venv/bin/python validate.py --strict   # thiếu độ phủ hoặc thiếu file audio cũng exit 1
```

Ngưỡng độ phủ: ≥ 300 câu, ≥ 200 mẫu audio, ≥ 20 người nói, đủ ba miền, có cả `yen_tinh` và `on`, bộ hồi quy 40–60 câu.

## Quy trình một lần đánh giá

1. **Kiểm tra dữ liệu**: `.venv/bin/python validate.py --strict`.
2. **Khởi động backend** (cục bộ hoặc staging; chạy cục bộ thì backend nghe ở cổng `5110`) với biến môi trường của cấu hình cần đo (bảng bên dưới).
3. **Chạy câu hỏi**:
   - chat: `.venv/bin/python run_text.py --base-url http://localhost:5110 --cau-hinh hybrid-tool`;
   - voice: `.venv/bin/python run_voice.py --ws-url ws://localhost:5110/ws/live --cau-hinh live-3-8`.
   `run_voice.py` phát từng file WAV (16-bit mono 16 kHz, xem `audio/README.md`) qua `/ws/live` theo thời gian thực và ghi `transcript_in`/`transcript_out`, tool, độ trễ vào `runs/*_voice.jsonl`. Voice không bắt buộc có file điểm; có thì `score.py voice` thêm các chỉ số chấm.
4. **Giám khảo LLM**: `.venv/bin/python judge.py llm runs/<file>.jsonl` (ra `runs/<file>.grades.jsonl`). Lệnh gọi giám khảo tối đa `--rpm` lần mỗi phút (mặc định 30), thử lại tối đa 3 lần mỗi câu (chờ 5 s rồi 30 s) và ghi từng điểm vào file ngay khi chấm, nên bị ngắt thì chạy lại cùng lệnh để chấm tiếp (xem mục chạy tiếp bên dưới).
5. **Chấm tay một mẫu**: `judge.py xuat-mau runs/<file>.jsonl` ra `runs/<file>.manual.csv`, gồm mẫu 20% phân tầng theo `loai` (không lấy câu lỗi) cộng **mọi** câu `can_cham_tay` (giám khảo LLM không chấm được; các câu này không thuộc mẫu ngẫu nhiên và không tính vào độ đồng thuận vì không có nhãn LLM). Người chấm điền **cả ba cột** `dung`, `sai_so_lieu`, `tu_choi` cho mỗi câu: `1`/`x`/`đúng` là có, `0`/`sai` là không. **Ô `sai_so_lieu` hoặc `tu_choi` để trống được hiểu là "không"**; câu để trống `dung` coi như chưa chấm và bị bỏ qua. Dòng `#huong_dan` ngay dưới tiêu đề nhắc lại quy ước này và được bỏ qua khi nhập. Sau đó chạy `judge.py nhap-tay runs/<file>.jsonl` để gộp vào file điểm và in độ đồng thuận (tỉ lệ trùng, Cohen's kappa). Câu có điểm tay thì điểm tay thắng, trừ câu lỗi: câu có `error` luôn giữ nhãn `loi`.
6. **Tính chỉ số**: `.venv/bin/python score.py text runs/<file>.jsonl` (hoặc `score.py voice ...`), ghi `results/<ngay>_<cauHinh>.json`.
7. **Commit `results/*.json`** để showcase hiển thị. Không commit `runs/`.

### Tham số các script

| Script | Tham số |
|---|---|
| `validate.py` | `--strict`, `--questions`, `--manifest` |
| `run_text.py` | `--base-url` và `--cau-hinh` (bắt buộc), `--subset hoi-quy`, `--ids a,b`, `--limit N`, `--rpm` (mặc định 15), `--out` |
| `run_voice.py` | `--ws-url` và `--cau-hinh` (bắt buộc), `--base-url`, `--audio-dir`, `--manifest`, `--ids`, `--limit`, `--per-minute` (mặc định 8), `--out` |
| `judge.py llm` | `run`, `--model`, `--rpm` (mặc định 30), `--lam-lai` |
| `judge.py xuat-mau` | `run`, `--ty-le` (mặc định 0,2), `--seed` (mặc định 42), `--ghi-de` |
| `judge.py nhap-tay` | `run` |
| `score.py text\|voice` | một hay nhiều file `runs/*.jsonl`, `--ngay`, `--mo-ta`, `--ghi-de`, `--questions`, `--out-dir` |
| `user_study.py` | `ket_qua.csv`, `--ngay`, `--mo-ta`, `--ghi-de`, `--out-dir` |

`--cau-hinh` quyết định tên file kết quả và phải khớp `^[a-z0-9]+(-[a-z0-9]+)*$`. Ngày trong tên file lấy theo giờ Việt Nam của lần chạy sớm nhất, trừ khi đặt `--ngay`. Ghi lại cùng ngày và cấu hình sẽ bị từ chối (exit 2) nếu không có `--ghi-de`.

### Chạy tiếp (resume) và chấm lại

Để chạy tiếp một lần chạy dở hoặc chạy lại các câu lỗi, chạy lại cùng lệnh với `--out` trỏ vào file thô cũ: runner bỏ qua các id đã xong và chạy lại các id có lỗi (bản ghi mới thay bản ghi cũ cùng `id`); file cũ khác `--cau-hinh` bị từ chối. Sau khi chạy tiếp, file điểm cũ không còn khớp: `score.py` **từ chối (exit 2)** khi file `.grades.jsonl` thiếu hoặc cũ (bản ghi không có điểm, hoặc nhãn `loi` lệch với trường `error`). Cách xử lý:

1. chạy lại `judge.py llm runs/<file>.jsonl`. Lệnh này chỉ chấm các câu cần chấm: câu chưa có điểm, câu `can_cham_tay`, và câu có nhãn `loi` lệch với trường `error` của bản ghi hiện tại. Điểm còn khớp, **kể cả điểm tay đã gộp**, được giữ nguyên. Cuối lệnh, file `.grades.jsonl` được viết lại gọn (mỗi id một dòng). Thêm `--lam-lai` để bỏ toàn bộ điểm cũ (kể cả điểm tay) và chấm lại từ đầu;
2. nếu đã chấm tay và vừa dùng `--lam-lai`, chạy lại `judge.py nhap-tay runs/<file>.jsonl`; file `.manual.csv` vẫn được giữ nên điểm tay được áp dụng lại. Đừng chạy `xuat-mau --ghi-de` trừ khi muốn bỏ điểm tay.

Câu bị đánh dấu `can_cham_tay` (giám khảo LLM lỗi hoặc trả sai định dạng sau 3 lần thử) **không tính** vào `tyLeDung` và được đếm ở `chiTiet.canChamTay`; `score.py` in cảnh báo khi còn câu như vậy. Cách xử lý: chạy lại `judge.py llm` (các câu này được chấm lại), hoặc chấm tay: `xuat-mau` luôn đưa chúng vào file CSV, rồi `nhap-tay`.

Với `score.py voice` gộp nhiều file: nếu chỉ một số file có `.grades.jsonl`, các chỉ số chấm (`tyLeDung`, ...) bị bỏ qua và có cảnh báo; chấm đủ mọi file để có các chỉ số này.

Runner cũng từ chối chạy tiếp vào file cũ khi `--base-url`/`--ws-url` khác, hoặc khi cấu hình máy chủ vừa đọc khác cấu hình đã ghi trong file (khi cả hai đều có). Khi đó hãy ghi ra file mới.

### Ngân sách Live

`run_voice.py` phát audio theo thời gian thực nên tiêu phút Live: 200 mẫu mất khoảng 60–100 phút trong ngân sách 300 phút mỗi ngày (`DailyMinuteBudget` mặc định). Giữ `--per-minute` (mặc định 8) và `--rpm` của `run_text.py` (mặc định 15) ở mức mặc định trừ khi máy chủ đã nới giới hạn. Với tập lớn hơn, chạy qua nhiều ngày bằng `--ids`/`--limit` rồi gộp nhiều file vào một lệnh `score.py voice`.

## Ma trận cấu hình

Đặt biến môi trường cho backend trước khi khởi động, rồi chạy runner với `--cau-hinh` tương ứng. Tên `cauHinh` chỉ là gợi ý, miễn khớp regex ở trên.

| cauHinh | Biến môi trường của backend |
|---|---|
| `hybrid-tool` | mặc định |
| `dense-tool` | `Rag__RetrievalMode=dense` |
| `hybrid-rag` | `Agent__EnabledTools__0=tim_kiem_tri_thuc` và `Agent__EnabledTools__1=chuyen_tiep_can_bo` |
| `chat-<model>` | `Agent__ChatModel=<model>` |
| `live-<model>` | `Live__Model=<model>` |

Lưu ý: mảng cấu hình .NET qua biến môi trường phải **đánh chỉ số** (`Agent__EnabledTools__0`, `Agent__EnabledTools__1`, ...). Giá trị phân cách bằng dấu phẩy (`Agent__EnabledTools=a,b`) **không bind được** thành mảng.

Mỗi cấu hình ra một file `results/<ngay>_<cauHinh>.json`; showcase so sánh chúng cạnh nhau.

**Độ trễ khi so cấu hình**: `latencyP50Ms`/`latencyP95Ms` của kết quả chat (`run_text.py`) là thời gian tới đoạn chữ đầu tiên (time-to-first-delta), chỉ dùng để so các cấu hình chat với nhau. Mục tiêu độ trễ của spec (p50 < 2000 ms, p95 < 3500 ms, từ lúc người dùng nói xong tới khi có âm thanh trả lời đầu tiên) chỉ được đo bởi kết quả voice (`run_voice.py`, cấu hình `live-*`).

## Chỉ số

Tất cả tỉ lệ là số 0–1, không phải phần trăm. Mục tiêu theo spec 1.2:

| Khóa `chiSo` | Định nghĩa | Mục tiêu |
|---|---|---|
| `tyLeDung` | số câu đúng / số câu đã có điểm. Câu lỗi (`error`) tính sai; câu chưa có điểm hoặc `can_cham_tay` bị loại khỏi mẫu số | ≥ 0,85 |
| `tyLeGoiToolDung` | trên câu hỏi số liệu (`loai = so_lieu`) có `tool_mong_doi`: tỉ lệ bản ghi không lỗi và đã gọi đủ các tool mong đợi (gọi thừa không bị trừ). Cùng tỉ lệ đó trên **mọi** câu có `tool_mong_doi` nằm ở `chiTiet.tyLeGoiToolDungTatCa` | ≥ 0,95 |
| `soCauSaiSoLieu` | số câu có số liệu sai (đếm tuyệt đối, không phải tỉ lệ) | = 0 |
| `tyLeTuChoiDung` | trên câu loại `khong_co_du_lieu` và `ngoai_pham_vi`: tỉ lệ từ chối đúng | ≥ 0,90 |
| `wer` | WER cấp corpus bằng `jiwer` trên văn bản đã chuẩn hóa | < 0,15 |
| `latencyP50Ms`, `latencyP95Ms` | độ trễ phản hồi đầu tiên, chỉ tính bản ghi không lỗi. Voice (`latency_ms`): từ lúc nói xong tới âm thanh trả lời đầu tiên, **đây là số đo mục tiêu của spec**. Chat (`latency_first_ms`): thời gian tới đoạn chữ đầu tiên (time-to-first-delta), chỉ để so các cấu hình chat, không phải mục tiêu của spec | p50 < 2000, p95 < 3500 (voice) |
| `sus` | điểm SUS trung bình, thang 0–100 | ≥ 70 |

Phần `chiTiet` (showcase bỏ qua trường lạ) có thêm: `soCau`/`soMau`, `soLoi`, `canChamTay`, `tyLeGoiToolDungTatCa`, `theoLoai` (`soCau`, `tyLeDung` theo `loai`), `dongThuan` (`soMau`, `tyLeTrung`, `kappa` giữa giám khảo LLM và người chấm tay), `cauHinhMayChu`.

**WER theo miền và độ ồn** nằm ở `chiTiet` của kết quả voice: `werTheoMien` (`bac`, `trung`, `nam`) và `werTheoTapAm` (`yen_tinh`, `on`), cùng `cer`. Dùng chúng để báo cáo sai khác giữa giọng các miền và giữa phòng yên với có tạp âm.

**Chuẩn hóa văn bản** trước khi tính WER/CER: Unicode NFC, chữ thường, dấu câu thành khoảng trắng, gộp khoảng trắng. Cặp có tham chiếu rỗng bị bỏ qua; transcript rỗng bị tính lỗi bằng toàn bộ số từ.

**Phân vị** dùng nội suy tuyến tính trên dãy đã sắp xếp: vị trí `(n-1)*q`, lấy giữa hai phần tử kề nhau (như `numpy.percentile` mặc định). p50 là trung vị, p95 là `q = 0,95`.

## Bộ hồi quy

~50 câu đánh dấu `hoi_quy: true`. Chạy mỗi lần sửa prompt và trước mỗi release lớn:

```bash
.venv/bin/python run_text.py --base-url http://localhost:5110 --cau-hinh hybrid-tool --subset hoi-quy
.venv/bin/python judge.py llm runs/<file>.jsonl
.venv/bin/python score.py text runs/<file>.jsonl --ngay 2027-03-01 --mo-ta "hồi quy trước release" --ghi-de
```

## Thử nghiệm người dùng (SUS + CSAT)

Mục tiêu tối thiểu **30 người** (ít hơn vẫn ghi được nhưng `chiTiet.duMauToiThieu = false` và có cảnh báo).

1. **Phiếu đồng ý**: trước khi thử, mỗi người đọc và ký phiếu nêu mục đích nghiên cứu, dữ liệu thu thập (điểm SUS/CSAT, ghi chú), việc tham gia tự nguyện và rút lui được bất cứ lúc nào, và kết quả chỉ báo cáo dạng tổng hợp.
2. **Mã ẩn danh**: mỗi người một mã `ND01`, `ND02`, ... Bảng đối chiếu mã với người (nếu cần) giữ riêng, ngoài repo. Phiếu và CSV **không ghi họ tên**; `user_study.py` từ chối mã không khớp `^ND\d{2,}$`.
3. **Thao tác**: cho người dùng thử trợ lý (chat hoặc nói) với 2–3 tình huống tuyển sinh thật, rồi điền phiếu.
4. **Phiếu SUS** (Brooke, 1996), thang 1 = hoàn toàn không đồng ý ... 5 = hoàn toàn đồng ý:

   | Cột | Câu |
   |---|---|
   | `q1` | Tôi nghĩ rằng tôi muốn sử dụng hệ thống này thường xuyên. |
   | `q2` | Tôi thấy hệ thống này phức tạp một cách không cần thiết. |
   | `q3` | Tôi thấy hệ thống này dễ sử dụng. |
   | `q4` | Tôi nghĩ rằng tôi cần sự hỗ trợ của một người có chuyên môn để có thể sử dụng hệ thống này. |
   | `q5` | Tôi thấy các chức năng trong hệ thống này được tích hợp tốt với nhau. |
   | `q6` | Tôi thấy hệ thống này có quá nhiều điểm không nhất quán. |
   | `q7` | Tôi cho rằng hầu hết mọi người sẽ học cách sử dụng hệ thống này rất nhanh. |
   | `q8` | Tôi thấy hệ thống này rất cồng kềnh khi sử dụng. |
   | `q9` | Tôi cảm thấy rất tự tin khi sử dụng hệ thống này. |
   | `q10` | Tôi cần phải học nhiều thứ trước khi có thể bắt đầu sử dụng hệ thống này. |

   Câu lẻ tính `a-1`, câu chẵn tính `5-a`, tổng nhân 2,5 (0–100). `sus` trong kết quả là trung bình các người; `chiTiet.susTrungVi` là trung vị.
5. **CSAT** (cột `csat`, không bắt buộc): "Nhìn chung, bạn hài lòng đến mức nào với câu trả lời của trợ lý?" (1 = rất không hài lòng ... 5 = rất hài lòng). `chiTiet.csatTrungBinh` là trung bình; `chiTiet.tyLeCsatHaiLong` là tỉ lệ người chấm từ 4 trở lên.
6. **Nhập và tính**: chép `user_study/sus_mau.csv` thành `user_study/ket_qua.csv` (mọi file khác trong `user_study/` bị `.gitignore` chặn, vì phiếu có ghi chú tự do; không commit phiếu thật), xóa dòng ví dụ `ND01` (`user_study.py` từ chối file còn dòng ví dụ), nhập mỗi người một dòng (cột `ma,q1..q10,csat,ghi_chu`), rồi:

   ```bash
   .venv/bin/python user_study.py user_study/ket_qua.csv --mo-ta "30 sinh viên và phụ huynh"
   ```

   ra `results/<ngay>_nguoi-dung.json`.

### Kịch bản phỏng vấn cán bộ tuyển sinh

Phỏng vấn ngắn (15–20 phút) sau khi cán bộ xem các câu trả lời mẫu và các ticket chuyển tiếp:

- Trợ lý trả lời đúng và đủ những câu thí sinh hỏi nhiều nhất không? Câu nào sai hoặc thiếu?
- Số liệu (điểm chuẩn, chỉ tiêu, học phí, lịch tuyển sinh) có chỗ nào lệch so với thông báo chính thức?
- Khi trợ lý từ chối hoặc chuyển cán bộ, thời điểm đó có hợp lý không? Ticket có đủ thông tin để xử lý ngay không?
- Giọng nói có nghe rõ, tự nhiên, đúng tên ngành và tên riêng không?
- Việc này giảm hay tăng khối lượng công việc của phòng tuyển sinh? Ước lượng số câu hỏi lặp lại mà trợ lý có thể đảm nhận.
- Rủi ro nào cần chặn trước khi mở cho thí sinh (thông tin cũ, hứa hẹn quá mức, dữ liệu cá nhân)?
- Cần bổ sung nội dung hay chức năng gì? Ai sẽ cập nhật tri thức khi có thông báo mới?

## Ghi chú phương pháp

- **Thiên lệch của giám khảo LLM**: giám khảo có thể ưu ái câu trả lời dài hoặc cùng "văn phong" với model được chấm, và có thể bỏ sót số liệu sai tinh vi. Vì vậy mẫu 20% phân tầng được chấm tay và báo độ đồng thuận (tỉ lệ trùng, Cohen's kappa); kappa thấp nghĩa là điểm LLM không đáng tin, cần xem lại tiêu chí hoặc chấm tay thêm. Nên đặt `EVAL_JUDGE_MODEL` khác model được chấm.
- **Mẫu**: dữ liệu mẫu trong repo không phải số liệu tuyển sinh thật; kết quả chỉ có giá trị khi đã thay bằng câu hỏi và nguồn thật.
- **Độ trễ** đo từ phía client trên máy chạy runner nên gồm cả mạng; ghi rõ điều kiện khi báo cáo. Độ trễ của kênh chat là thời gian tới đoạn chữ đầu tiên; chỉ kết quả voice đo đúng mục tiêu độ trễ của spec (nói xong tới âm thanh đầu tiên).
- **Một lần chạy một cấu hình**: không trộn các lần chạy khác `cau_hinh` hoặc khác `cauHinhMayChu`.
