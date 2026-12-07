import type { ReactNode } from "react";
import { isSafeHttpUrl } from "../safeUrl";

export interface Column<T> {
  header: string;
  cell: (row: T) => ReactNode;
}

export function Source({ ten, url }: { ten: string | null; url: string | null }) {
  if (!isSafeHttpUrl(url)) return <>{ten ?? "—"}</>;
  return (
    <a href={url} target="_blank" rel="noopener noreferrer">
      {ten ?? url}
    </a>
  );
}

export default function DataSection<T>({
  title,
  columns,
  rows,
}: {
  title: string;
  columns: Column<T>[];
  rows: T[];
}) {
  return (
    <>
      <h2>{title}</h2>
      {rows.length === 0 ? (
        <p>Chưa có dữ liệu.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                {columns.map((c) => (
                  <th key={c.header}>{c.header}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={i}>
                  {columns.map((c) => (
                    <td key={c.header}>{c.cell(r)}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
}
