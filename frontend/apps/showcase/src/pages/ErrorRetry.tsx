export default function ErrorRetry({ onRetry }: { onRetry: () => void }) {
  return (
    <div role="alert">
      <p>Không tải được dữ liệu. Vui lòng thử lại.</p>
      <button type="button" onClick={onRetry}>
        Thử lại
      </button>
    </div>
  );
}
