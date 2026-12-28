import type { ElementTable, RenderElement, RenderSurface } from 'claude-code'

import type { Post } from '../types'
import { INK, lanternOf, shapeOf } from './lantern'
import { oneLine, widthOf } from './paper'

type Text = Pick<ElementTable, 'Text'>

/** How the ends of a tape are cut, for four lanterns: the wide one, the slim one, the one that is wider at the top, and the hexagon. */
const ENDS = [
  [' ', ' '],
  ['▐', '▌'],
  ['▀', '▀'],
  ['▄', '▄'],
] as const

/** Beside a name: the guest has asked for quiet until it has committed. In the place of its lamp, or before the tape where there is no lamp. */
export const QUIET = '⊖'

/** What a tape takes, whatever its ends look like. */
export const tapeWidth = (name: string) => widthOf(oneLine(name)) + 2

/**
 * A name on a tape in its guest's colour. The ends are cut in one of four ways, from the name alone like the colour, so that of two with nearly the
 * same colour three in four can still be told apart.
 */
export function Tape({ Text }: Text, surface: RenderSurface, name: string): RenderElement {
  const color = lanternOf(name)
  const called = oneLine(name)
  // Half blocks are only sure to meet the letters beside them in a terminal.
  const [left, right] = surface === 'terminal' ? ENDS[shapeOf(name)] ?? ENDS[0] : ENDS[0]
  const End = (cut: string) => (cut === ' ' ? <Text backgroundColor={color}> </Text> : <Text color={color}>{cut}</Text>)
  return (
    <Text>
      {End(left)}
      <Text color={INK} backgroundColor={color} bold>{called}</Text>
      {End(right)}
    </Text>
  )
}

/** Who has said something: a guest, the person, or somebody at a shell, whom nobody has checked. */
export function Author(table: Text, surface: RenderSurface, name: string, kind: Post['fromKind']): RenderElement {
  const { Text } = table
  return kind === 'person' ? (
    <Text inverse bold>{` ${oneLine(name)} `}</Text>
  ) : kind === 'shell' ? (
    <Text dimColor>{` ${oneLine(name)} `}</Text>
  ) : (
    Tape(table, surface, name)
  )
}
