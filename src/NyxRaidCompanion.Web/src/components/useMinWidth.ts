import { useEffect, useState } from "preact/hooks";

function readMinWidthMatch(minWidth: number): boolean {
  if (typeof window === "undefined") return false;
  if (typeof window.matchMedia === "function") {
    return window.matchMedia(`(min-width: ${minWidth}px)`).matches;
  }
  return window.innerWidth >= minWidth;
}

/**
 * Reactive media-query hook for `(min-width: <px>)`.
 */
export function useMinWidth(minWidth: number): boolean {
  const [matches, setMatches] = useState(() => readMinWidthMatch(minWidth));

  useEffect(() => {
    if (typeof window === "undefined") return;
    if (typeof window.matchMedia !== "function") {
      const onResize = () => setMatches(window.innerWidth >= minWidth);
      onResize();
      window.addEventListener("resize", onResize);
      return () => window.removeEventListener("resize", onResize);
    }

    const mql = window.matchMedia(`(min-width: ${minWidth}px)`);
    setMatches(mql.matches);
    const onChange = (e: MediaQueryListEvent) => setMatches(e.matches);
    if (typeof mql.addEventListener === "function") {
      mql.addEventListener("change", onChange);
      return () => mql.removeEventListener("change", onChange);
    }
    mql.addListener(onChange);
    return () => mql.removeListener(onChange);
  }, [minWidth]);

  return matches;
}
