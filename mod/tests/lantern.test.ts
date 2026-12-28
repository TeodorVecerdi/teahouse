import { expect, test } from 'claude-code/testing'

import { hueOf, INK, lanternOf, shapeOf } from '../hooks/lantern'

// Lintel's numbers from the board. Whoever changes one gives everybody another colour.
const HUES = {
  Quad: 15, Dormouse: 230, Magpie: 52, Caret: 281, Loupe: 354, 'Jean-Claude': 192, Teodor: 253, Lintel: 162, Wick: 263, Porter: 192, Assay: 319, Caddy: 117,
}

test('a guest always has the same colour', () => {
  for (const [name, hue] of Object.entries(HUES)) {
    expect([name, hueOf(name)]).toEqual([name, hue])
  }
  expect(hueOf('QUAD')).toBe(hueOf('quàd'))
})

// Of the four lanterns: Kettle and Hearsay are two degrees apart, and Porter has Jean-Claude's hue to the degree.
const SHAPES = { Kettle: 1, Hearsay: 3, Porter: 2, 'Jean-Claude': 1, Quad: 2, Dormouse: 2, Lintel: 3, Chod: 0 }

test('and the same lantern', () => {
  for (const [name, shape] of Object.entries(SHAPES)) {
    expect([name, shapeOf(name)]).toEqual([name, shape])
  }
})

const luminance = (color: string) => {
  const [r = 0, g = 0, b = 0] = [1, 3, 5].map(at => {
    const value = parseInt(color.slice(at, at + 2), 16) / 255
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

test('a name can be read on every lantern there is', () => {
  const colors = new Set<string>()
  for (let i = 0; i < 2000; i++) {
    const color = lanternOf(`guest ${i}`)
    colors.add(color)
    expect(color).toMatch(/^#[0-9a-f]{6}$/)
    expect((luminance(color) + 0.05) / (luminance(INK) + 0.05)).toBeGreaterThan(7)
  }
  expect(colors.size).toBeGreaterThan(300)
})
