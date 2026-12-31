import { useTheme, type ThemeName } from './themeContext';

interface ThemeOption {
  readonly name: ThemeName;
  readonly title: string;
  /** Preview: navigation, canvas and accent colour. */
  readonly swatch: readonly [string, string, string];
}

const OPTIONS: readonly ThemeOption[] = [
  { name: 'classic', title: 'Classic Theme', swatch: ['#dde2ea', '#f4f6f9', '#000916'] },
  { name: 'modern', title: 'Modern Theme', swatch: ['#000916', '#fff6e9', '#d2a552'] },
];

function Swatch({ colors: [navigation, canvas, accent] }: { readonly colors: ThemeOption['swatch'] }) {
  return (
    <span aria-hidden="true" className="flex h-9 w-full overflow-hidden rounded border border-line" style={{ background: canvas }}>
      <span className="w-1/4" style={{ background: navigation }} />
      <span className="m-2 h-1.5 w-1/2 rounded-full" style={{ background: accent }} />
    </span>
  );
}

/** Theme choice in the user menu: two native radio buttons shown as small previews. */
export function ThemeOptions() {
  const { choice, setChoice } = useTheme();
  return (
    <fieldset className="m-0 border-0 border-b border-solid border-line px-4 pb-3 pt-2.5">
      <legend className="float-left mb-1.5 p-0 text-xs font-semibold text-ink-muted">Theme</legend>
      <div className="clear-both grid grid-cols-2 gap-2">
        {OPTIONS.map(({ name, title, swatch }) => (
          <label key={name} className="cursor-pointer rounded-md border border-line p-1.5 text-center text-xs text-ink transition-colors duration-200 hover:border-brand-primary has-checked:border-brand-primary has-checked:font-semibold has-checked:ring-1 has-checked:ring-brand-primary has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-brand-primary">
            <input type="radio" name="theme" value={name} checked={choice === name} onChange={() => setChoice(name)} className="sr-only" />
            <Swatch colors={swatch} />
            <span className="mt-1.5 block whitespace-nowrap">{title}</span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
