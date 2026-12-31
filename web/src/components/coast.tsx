import { Link } from "react-router";
import { useWidth } from "./time-chart";

export type Light = { id: string; name: string; to: string; state: "bad" | "good" | "quiet"; text: string };

/** The coast at night. Every service and monitor is a light on it, and the one with a problem calls for attention. */
export function Coast({ lights }: { lights: Light[] }) {
  const shown = lights.toSorted((a, b) => Number(b.state === "bad") - Number(a.state === "bad")).slice(0, 14).toSorted((a, b) => a.id.localeCompare(b.id));
  const [box, width] = useWidth(1000);
  const horizon = 172, ray = Math.min(250, width / 5);
  // Heights that look like chance but stay the same for the same light.
  const seed = (text: string) => [...text].reduce((sum, letter) => (sum * 31 + letter.charCodeAt(0)) % 997, 7);
  const places = shown.map((light, index) => ({ ...light, x: ((index + 0.5) / shown.length) * width, tall: 26 + (seed(light.name) % 34) }));
  return (
    <div ref={box} className="night relative overflow-hidden rounded-xl">
      <svg viewBox={`0 0 ${width} 268`} width={width} height={268} className="-mb-14 block sm:mb-0" aria-hidden>
        <defs>
          <linearGradient id="sky" x2="0" y2="1"><stop stopColor="#050f18" /><stop offset="0.72" stopColor="#0c2b40" /><stop offset="1" stopColor="#1c4a5f" /></linearGradient>
          <linearGradient id="sea" x2="0" y2="1"><stop stopColor="#0d2f42" /><stop offset="1" stopColor="#06141e" /></linearGradient>
          <radialGradient id="glow"><stop stopColor="#ffe3a0" stopOpacity="0.95" /><stop offset="0.3" stopColor="#ffc857" stopOpacity="0.4" /><stop offset="1" stopColor="#ffc857" stopOpacity="0" /></radialGradient>
          <radialGradient id="alarm"><stop stopColor="#ffd3ca" stopOpacity="0.95" /><stop offset="0.3" stopColor="#ff6b52" stopOpacity="0.55" /><stop offset="1" stopColor="#ff6b52" stopOpacity="0" /></radialGradient>
          <linearGradient id="ray" x2="1"><stop stopColor="#ff8b75" stopOpacity="0.5" /><stop offset="1" stopColor="#ff8b75" stopOpacity="0" /></linearGradient>
        </defs>
        <rect width={width} height={horizon} fill="url(#sky)" />
        {Array.from({ length: Math.round(width / 20) }, (_, index) => <circle key={index} cx={((index * 0.618) % 1) * width} cy={((index * 0.755) % 1) * 125} r={index % 7 === 0 ? 1.3 : 0.7} fill="#dcecf5" opacity={0.25 + (index % 5) * 0.12} />)}
        <path transform={`scale(${width / 1200} 1)`} d={`M0 ${horizon}V150C90 138 150 158 240 148S380 126 470 146 640 160 730 142 900 132 980 150 1120 138 1200 146V${horizon}Z`} fill="#07141d" />
        <rect y={horizon} width={width} height={268 - horizon} fill="url(#sea)" />
        <g className="swell" stroke="#5d8ba3" strokeLinecap="round" opacity="0.35">{Array.from({ length: Math.round(width / 35) }, (_, index) => { const x = ((index * 0.618) % 1) * width, y = horizon + 10 + ((index * 0.755) % 1) * 82; return <path key={index} d={`M${x} ${y}h${14 + (index % 5) * 9}`} strokeWidth={1.2} />; })}</g>
        {places.map((light) => {
          const y = horizon - light.tall, color = light.state === "bad" ? "#ff806b" : "#ffc857";
          return (
            <g key={light.id}>
              <path d={`M${light.x - 5} ${horizon}L${light.x - 3} ${y}h6L${light.x + 5} ${horizon}Z`} fill={light.state === "quiet" ? "#2b4a5c" : "#d9e6ed"} /><rect x={light.x - 4.5} y={y - 8} width={9} height={8} rx={1.5} fill={light.state === "quiet" ? "#38586a" : color} />
              {light.state !== "quiet" && <g className={light.state === "bad" ? "blink" : ""}>
                {light.state === "bad" && <><path d={`M${light.x} ${y - 4}L${light.x + ray} ${y - 4 - ray * 0.16}V${y - 4 + ray * 0.14}Z`} fill="url(#ray)" /><path d={`M${light.x} ${y - 4}L${light.x + ray} ${y - 4 - ray * 0.16}V${y - 4 + ray * 0.14}Z`} fill="url(#ray)" transform={`translate(${light.x * 2} 0) scale(-1 1)`} /></>}
                <circle cx={light.x} cy={y - 4} r={Math.min(light.state === "bad" ? 44 : 26, width / 14)} fill={`url(#${light.state === "bad" ? "alarm" : "glow"})`} />
                <path d={`M${light.x - 3} ${horizon + 5}h6l5 ${light.tall * 1.1}h-16Z`} fill={color} opacity="0.22" />
              </g>}
            </g>
          );
        })}
      </svg>
      <ul className="absolute inset-0 hidden sm:block">{places.map((light) => <li key={light.id} className="absolute inset-y-0" style={{ left: `${(light.x / width) * 100}%`, width: `${96 / shown.length}%`, translate: "-50%" }}>
        <Link to={light.to} className="group flex h-full flex-col items-center justify-end rounded-lg pb-2.5 text-center text-xs"><span className={`line-clamp-2 max-w-full px-0.5 [overflow-wrap:anywhere] leading-tight font-semibold ${light.state === "bad" ? "text-down" : "text-ink"} group-hover:underline`}>{light.name}</span><span className="line-clamp-1 text-muted">{light.text}</span></Link>
      </li>)}</ul>
    </div>
  );
}
