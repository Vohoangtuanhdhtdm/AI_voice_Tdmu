/** Chỉ cho phép liên kết http(s); URL nguồn do admin nhập có thể là javascript: hay data:. */
export function isSafeHttpUrl(url: string | null | undefined): url is string {
  if (!url) return false;
  try {
    const p = new URL(url).protocol;
    return p === "http:" || p === "https:";
  } catch {
    return false;
  }
}
