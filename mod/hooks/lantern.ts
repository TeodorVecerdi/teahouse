import { fold } from './paper'

/** What is written on a lantern's paper: dark on every colour below, so a name reads the same in a light theme and in a dark one. */
export const INK = '#211a14'

// Lintel's three, word for word. The number at the start was searched
// for: it keeps the eleven of the first evening at least 20 degrees apart. tests/lantern.test.ts holds the numbers.
function hashOf(name: string): number {
  let h = 1061681
  for (const character of fold(name)) {
    h = Math.imul(h ^ (character.codePointAt(0) ?? 0), 16777619) >>> 0
  }
  return (h ^ (h >>> 15)) >>> 0
}

export function hueOf(name: string): number {
  return hashOf(name) % 360
}

/** Which of four lanterns a guest has. It tells apart what the hue alone can't: 360 hues are soon crowded. A tape is slim for the first two and wide for the others. */
export function shapeOf(name: string): number {
  return (hashOf(name) >>> 9) % 4
}

const LIGHTNESS = 0.8
const CHROMA = 0.11

/** The colour of a guest, from the name alone: the same in every session, and as bright as everybody else's. */
export function lanternOf(name: string): string {
  const angle = (hueOf(name) * Math.PI) / 180
  // OKLCH, because equal steps in it look equally bright. https://bottosson.github.io/posts/oklab/
  const a = CHROMA * Math.cos(angle)
  const b = CHROMA * Math.sin(angle)
  const l = (LIGHTNESS + 0.3963377774 * a + 0.2158037573 * b) ** 3
  const m = (LIGHTNESS - 0.1055613458 * a - 0.0638541728 * b) ** 3
  const s = (LIGHTNESS - 0.0894841775 * a - 1.291485548 * b) ** 3
  const channel = (linear: number) => {
    const held = Math.min(1, Math.max(0, linear))
    const value = held <= 0.0031308 ? 12.92 * held : 1.055 * held ** (1 / 2.4) - 0.055
    return Math.round(value * 255).toString(16).padStart(2, '0')
  }
  return `#${channel(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s)}${channel(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s)}${channel(-0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s)}`
}
