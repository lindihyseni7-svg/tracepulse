import type { Edge } from "./types";

export type Node = { id: string; x: number; y: number };
export type Layout = { nodes: Node[]; width: number; height: number };

/** Puts the callers on the left and what they call on the right. Neighbors move next to each other, so few lines cross. */
export function layoutMap(names: string[], edges: Edge[], stepX = 210, stepY = 92): Layout {
  const all = [...new Set([...names, ...edges.flatMap((edge) => [edge.from, edge.to])])];
  const below = new Map(all.map((name) => [name, edges.filter((edge) => edge.from === name && edge.to !== name).map((edge) => edge.to)]));
  // The column is the longest way from a start. The limit ends circles.
  const column = new Map(all.map((name) => [name, 0]));
  for (let round = 0; round < all.length; round++) {
    let moved = false;
    for (const [from, targets] of below) for (const to of targets) if (column.get(to)! <= column.get(from)! && column.get(from)! < all.length - 1) { column.set(to, column.get(from)! + 1); moved = true; }
    if (!moved) break;
  }
  const used = [...new Set(column.values())].sort((a, b) => a - b);
  const columns = used.map((value) => all.filter((name) => column.get(name) === value));
  const above = new Map(all.map((name) => [name, edges.filter((edge) => edge.to === name).map((edge) => edge.from)]));
  for (let round = 0; round < 4; round++) {
    for (const [index, items] of columns.entries()) {
      const near = round % 2 === 0 ? above : below;
      const place = new Map(columns.flatMap((names) => names.map((name, at) => [name, (at + 0.5) / names.length] as const)));
      const middle = (name: string) => { const linked = near.get(name)!.filter((other) => other !== name); return linked.length ? linked.reduce((sum, other) => sum + place.get(other)!, 0) / linked.length : place.get(name)!; };
      columns[index] = items.map((name) => ({ name, at: middle(name) })).sort((a, b) => a.at - b.at || a.name.localeCompare(b.name)).map((item) => item.name);
    }
  }
  const height = Math.max(1, ...columns.map((names) => names.length)) * stepY;
  return { width: Math.max(1, columns.length) * stepX, height, nodes: columns.flatMap((names, index) => names.map((id, at) => ({ id, x: (index + 0.5) * stepX, y: ((at + 0.5) / names.length) * height }))) };
}
