// The frame's side of the page (Components/Layout/MainLayout.razor): what this browser keeps for it (the look, the
// list of pages open or as a strip of icons, the side panel that was open), what only the page can know (whether the
// system is dark, how wide the window is), and a helper the camera uses.
(() => {
    const root = document.documentElement;
    const LOOK = 'TinkerCNC.Look';
    const NAV = 'tinkercnc.nav';
    const PANEL = 'tinkercnc.panel';
    const system = matchMedia('(prefers-color-scheme: dark)');
    // Below "narrow" the names of the pages lie over the page while they are shown; on a "phone" the strip of icons
    // goes too, and the list opens from the button in the bar. The same widths are in css/frame.css.
    const narrow = matchMedia('(max-width: 999.98px)');
    const phone = matchMedia('(max-width: 599.98px)');
    let frame = null; // the frame's .NET side, while there is one

    const kept = (store, key) => { try { return store().getItem(key); } catch { return null; } };
    const keep = (store, key, value) => {
        try { value == null ? store().removeItem(key) : store().setItem(key, value); } catch { /* not kept, still applied */ }
    };
    const cookie = name => document.cookie.split('; ').find(part => part.startsWith(name + '='))?.slice(name.length + 1) ?? null;
    const tell = (method, ...args) => frame?.invokeMethodAsync(method, ...args).catch(() => { });
    const width = () => phone.matches ? 'phone' : narrow.matches ? 'narrow' : 'wide';

    // Light or dark as the cookie says ("look.mode"), or as the system does: the same rule as in App.razor.
    const applyMode = () => {
        const mode = (cookie(LOOK) ?? '').split('.')[1];
        root.dataset.theme = mode === 'dark' || (mode !== 'light' && system.matches) ? 'dark' : 'light';
    };
    system.addEventListener('change', () => { applyMode(); tell('SystemDark', system.matches); });
    narrow.addEventListener('change', () => tell('Width', width()));
    phone.addEventListener('change', () => tell('Width', width()));

    // A link may ask for the settings: "#settings" or "#settings-language" at the end of any address. It is taken
    // out of the address once read, so that a reload does not open them again.
    const settingsAsked = () => {
        const asked = location.hash.match(/^#settings(?:-([a-z]+))?$/);
        if (!asked) return null;
        history.replaceState(history.state, '', location.pathname + location.search);
        return asked[1] ?? '';
    };
    window.addEventListener('hashchange', () => {
        const part = settingsAsked();
        if (part !== null) tell('Settings', part);
    });

    // Enter in a one-line field of a dialog presses the dialog's main button, the one marked data-default. Enter
    // counts only when it was pressed in the field it is released in; on key-up the field has already reported
    // what was typed, so the button acts on that. A list that is open under a field takes its Enter itself.
    const NO_ENTER = ['checkbox', 'radio', 'file', 'button', 'submit', 'range'];
    let enterDownOn = null;
    document.addEventListener('keydown', event => { if (event.key === 'Enter') enterDownOn = event.target; });
    document.addEventListener('keyup', event => {
        if (event.key !== 'Enter') return;
        const pressedOn = enterDownOn, field = event.target;
        enterDownOn = null;
        if (pressedOn !== field || event.isComposing || !(field instanceof HTMLInputElement) || NO_ENTER.includes(field.type)) return;
        if (field.readOnly || field.getAttribute('aria-expanded') === 'true' || field.closest('.mud-select, .mud-autocomplete')) return;
        field.closest('.mud-dialog')?.querySelector('[data-default]:not([disabled])')?.click();
    });

    // Escape closes a side panel that lies over the page (css/frame.css: a narrow window), which is the way back to
    // what it covers, the running job's Stop among it. Beside the page a panel stays. What is open above the panel,
    // a dialog or a menu, takes its Escape itself.
    document.addEventListener('keydown', event => {
        if (event.key !== 'Escape' || event.defaultPrevented) return;
        const main = document.querySelector('.mud-main-content');
        const over = document.querySelector('.side-panel.mud-drawer--open') && main && parseFloat(getComputedStyle(main).marginRight) === 0;
        if (!over || document.querySelector('.mud-dialog, .mud-popover-open:not(.mud-tooltip)')) return;
        tell('PanelLeft');
    });

    window.tinkercnc = {
        fullscreen: el => { if (el && el.requestFullscreen) el.requestFullscreen(); },

        frame: {
            // The frame is there: from now on it hears what changes. Answers what it has to know to draw itself.
            start: reference => {
                frame = reference;
                return {
                    look: cookie(LOOK),
                    dark: system.matches,
                    width: width(),
                    touch: !matchMedia('(pointer: fine)').matches,
                    names: kept(() => localStorage, NAV) !== 'collapsed',
                    panel: kept(() => sessionStorage, PANEL),
                    settings: settingsAsked(),
                };
            },
            stop: () => { frame = null; },
            // A look or a mode was chosen: this browser keeps it for five years, as it keeps the language.
            look: value => {
                document.cookie = `${LOOK}=${value}; path=/; max-age=157680000; samesite=lax`;
                applyMode();
            },
            names: shown => keep(() => localStorage, NAV, shown ? 'expanded' : 'collapsed'),
            panel: key => keep(() => sessionStorage, PANEL, key),
        },
    };
})();
