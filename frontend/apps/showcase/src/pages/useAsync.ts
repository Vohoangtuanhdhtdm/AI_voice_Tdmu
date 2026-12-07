import { useCallback, useEffect, useRef, useState } from "react";

export type AsyncState<T> =
  | { status: "loading" }
  | { status: "error" }
  | { status: "ok"; data: T };

/** Tải dữ liệu; đổi `key` thì tải lại. `fn` được giữ trong ref nên không cần khai báo deps. */
export function useAsync<T>(key: string, fn: () => Promise<T>): [AsyncState<T>, () => void] {
  const fnRef = useRef(fn);
  fnRef.current = fn;
  const [state, setState] = useState<AsyncState<T>>({ status: "loading" });
  const [tick, setTick] = useState(0);
  useEffect(() => {
    let live = true;
    setState({ status: "loading" });
    fnRef.current().then(
      (data) => {
        if (live) setState({ status: "ok", data });
      },
      (err) => {
        console.error(err);
        if (live) setState({ status: "error" });
      },
    );
    return () => {
      live = false;
    };
  }, [key, tick]);
  const retry = useCallback(() => setTick((t) => t + 1), []);
  return [state, retry];
}
