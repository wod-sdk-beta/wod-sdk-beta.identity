# brand/

*Last updated: 2026-11-26*

> The brand of Identity's hosted pages: sign-in, account and admin console. Rules:
> `wow-two-ws/conventions/development/capability-forms.md` § Theming.

| Part | Value |
|---|---|
| Name | Identity; an instance shows its owner's brand name on the hosted pages |
| Icon | Keyway |
| Default theme | the SDK theme `platform`, the shared look of the platform apps (proposed) |
| Theme source | an SDK theme picked by name in the instance's configuration |
| One look per instance | brand name, theme and an optional background from `Identity:Pages`, since an instance serves one product (Ocharo's uses `ocharo`); no app overrides it, and `?clientId=` never changes it (2026-11-01) |
| Languages | `uz`, `ru`, `en` |

- the hosted pages are built on the fe sdk, so every SDK theme ships in the image.
- embedded parts from `@wow-two-beta/fe-identity` take the consuming app's theme and have no theme setting.
- hosted pages load no third-party assets: fonts, icons and scripts ship in the image (proposed, Q19).

## Keyway

![Keyway on light and dark surfaces at 16, 20, 24 and 32 pixels](icon-review.png)

- the two pieces share a `25°` cut. Measure the gap perpendicular to the cut.
- use a `4`-unit gap from `24` CSS px. Use `6` units in smaller slots.
- the visible height is `48` in a `64 × 64` viewBox. Rounded joins use a `3`-unit radius.
- light surfaces use navy `#23324F` and green `#0D7350`. Dark surfaces use off-white `#F5FCF9` and mint `#67E1AB`.
- allow clear space of one quarter of the visible height around standalone placements.
- use a `16` CSS px slot or larger. The touch icon uses an opaque evergreen `#182520` carrier.
- the browser tab and the default Identity console use Keyway. Named instances use their monogram in the console.
- shared geometry follows `wow-two-ws/conventions/design/identity/logo-system.md`.

## Source and exports

The editable masters are [light](icons/short-colored-light.svg) and [dark](icons/short-colored-dark.svg).
The favicons use the `6`-unit geometry. Use `rsvg-convert` 2.60.0 to rasterize the touch icon at `180 × 180`.

| Master | SHA-256 |
|---|---|
| Light | `b43149e51d8faed29fe771d018728762113a848782fb1a4153456f9cfb680cde` |
| Dark | `7524e8b49514d6815a7f9a6895132c832b05887184bfc3f07a4031fbae014225` |

```sh
web=engineering/codebase/identity.frontend-services/apps/web
cp product/brand/icons/short-colored-light.svg "$web/src/presentation/console/assets/brand-mark-light.svg"
cp product/brand/icons/short-colored-dark.svg "$web/src/presentation/console/assets/brand-mark-dark.svg"
rsvg-convert -b '#182520' -w 180 -h 180 product/brand/icons/short-colored-dark.svg -o "$web/public/apple-touch-icon.png"
```
