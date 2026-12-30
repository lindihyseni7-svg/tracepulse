type Theme = "light" | "dark";
const read = () => localStorage.getItem("theme") as Theme | null;

export function applyTheme(theme = read()) { if (theme) document.documentElement.dataset.theme = theme; }

export function switchTheme() {
  const now = read() ?? (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");
  const next = now === "dark" ? "light" : "dark";
  localStorage.setItem("theme", next);
  applyTheme(next);
}
