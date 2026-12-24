# Design

## The idea

In Malaysia, offices still use carbonless paper: the order is pink, the goods note is yellow, the invoice is blue. When a printer runs those colours slightly out of line, the page is **out of register**. A pewter maker, meanwhile, strikes a small **touchmark** into work that is finished.

Touchmark takes both. Three coloured bars should end in the same place. What sticks out is the money at risk. When all six questions are answered, the mark closes.

## The mark

A hexagon of six separate sides around a T. It is the logo, the status and the progress bar at once.

| Side | State | Colour |
|---|---|---|
| Struck | Passed | Carbon blue |
| Open | Not started | Pewter grey |
| Waiting | A person has to act | Yellow |
| Failed | Stopped | Red |

The sides always mean the same thing, clockwise from the top: Read, Sums, Supplier, Single, Match, Authority. A person who knows the order can read a list of fifty invoices without reading a word. For a screen reader, the mark says how many checks passed and names the rest.

## Colour

| Name | Hex | Used for | Contrast |
|---|---|---|---|
| Ink | `#12173a` | Text | 17.4 on white, 15.3 on the bench |
| Carbon | `#2536a0` | Actions, links, struck sides | 9.9 on white |
| Deep | `#151c50` | Top bar | |
| Order pink | `#f2a7bb` | Everything from the purchase order | 9.1 under ink |
| Goods yellow | `#f2cc3d` | Everything from the goods note | 11.1 under ink |
| Invoice blue | `#9cc4e8` | Everything from the invoice | 9.5 under ink |
| Stop red | `#cb2d27` | Failed checks, overcharge | 5.3 on white |
| Pass green | `#0f7a57` | Approve, verified | 5.3 on white |
| Muted | `#515c74` | Secondary text | 6.7 on white, 5.9 on the bench |
| Bench | `#edf1f1` | Page background | |

Pink, yellow and blue are never decoration. If something is pink, it comes from the order. Colour is never the only sign: every state also has a word, and missing quantity is hatched as well as red.

## Type

One family in three widths, Sofia Sans, served from our own address (124 KB for all weights).

| Width | Used for |
|---|---|
| Extra condensed, heavy | Headings and large amounts, like figures on a delivery form |
| Semi condensed | Section titles, tags, small labels |
| Normal | Reading and tables |

Numbers in tables use figures of equal width and line up on the right.

## Layout

- Square corners, no shadows on panels, no gradients. Paper has edges.
- Work on the left, facts and explanation on the right. One column below 1080 px.
- One solid button on each screen: the most likely next step. Its name says what happens.
- The scanned page and its fields sit side by side, and the place a value came from is outlined.
- Perforated lines separate a comparison from its result, like the tear line on a form.

## Words

- A hold is one sentence with the numbers in it: "Billed for 100, received 90."
- Buttons name the act: "Record a credit note", never "Submit".
- An error says what happened and what to do, and whether anything was changed.
- An empty page says why it is empty.

## Keyboard

| Key | Does |
|---|---|
| `J`, `K` | Next and previous row |
| `Enter` | Opens the row, or accepts a field |
| `/` | Searches invoices |
| `G` then a letter | Goes to a page |
| `?` | Lists the keys |

On the reading bench, `Tab` visits only doubtful fields, and `Enter` accepts one and moves on. A whole invoice can be confirmed without a mouse, and a test does exactly that.

## Accessibility

Every page is checked against WCAG 2.1 AA with axe in the pipeline. Focus is always visible, dialogs are native, targets for gloved hands on the goods page are at least 96 px, and reduced motion is respected.
