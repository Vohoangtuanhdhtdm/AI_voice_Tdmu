export const config = {
  apiBase: (import.meta.env.VITE_API_BASE ?? "http://localhost:5110").replace(/\/$/, ""),
};
