// The keyboard keeps its place when the control it is on goes: a button that turned into another one (Stop into
// Confirm stop, Pause into Resume), one that cannot be pressed while its action runs, an alert that was answered.
// The browser would drop the focus to the page, from where Tab begins anew and a dialog or a panel no longer hears
// Escape. The focus goes to the button that took the place, or back to the one that can be pressed again, or to the
// dialog or side panel it was in; nowhere else, so that nobody's next Enter presses something unexpected.
(() => {
    const BUTTONS = 'button, a[href], [role="button"], [role="tab"]';
    const BOXES = '.mud-dialog, .side-panel-body';
    const NEAR = 3; // how far up a group may be whose button took the place

    let held = null;     // the control that has, or just lost, the focus, and where it stands
    let keyDown = false; // a key kept pressed must not press the button that comes next, too

    const buttonsOf = group => [...group.querySelectorAll(BUTTONS)];

    document.addEventListener('focusin', event => {
        const control = event.target, around = [];
        for (let up = control.parentElement; up && up !== document.body; up = up.parentElement) around.push(up);
        const isButton = control.matches(BUTTONS), inMenu = !!control.closest('.mud-popover');
        held = {
            control,
            groups: isButton ? around.slice(0, NEAR).map(group => ({ group, place: buttonsOf(group).indexOf(control) })) : [],
            box: around.find(up => up.matches(BOXES)),
            opener: inMenu ? (held?.inMenu ? held.opener : held) : null, // a menu goes with the choice made in it
            inMenu,
        };
    });
    // The focus left a control that is still there: the user's own doing.
    document.addEventListener('focusout', event => {
        const control = event.target;
        setTimeout(() => {
            if (held?.control === control && control.isConnected && !control.disabled && document.hasFocus() && document.activeElement !== control) held = null;
        });
    });

    const restore = () => {
        if (!held || keyDown) return;
        const { control, groups, box, opener } = held;
        const now = document.activeElement;
        if (now && now !== document.body) return;
        if (!control.isConnected && opener) {
            held = opener;
            restore();
            return;
        }
        if (control.isConnected) {
            if (!control.disabled) control.focus({ preventScroll: true });
            return; // not to be pressed for now: it gets the focus back once it can be
        }
        const near = groups.find(({ group }) => group.isConnected);
        const next = near && buttonsOf(near.group)[near.place];
        if (next && !next.disabled) next.focus({ preventScroll: true });
        else if (box?.isConnected) {
            if (!box.hasAttribute('tabindex')) box.tabIndex = -1;
            box.focus({ preventScroll: true });
        }
        else if (!next) held = null;
    };

    document.addEventListener('keydown', () => { keyDown = true; }, true);
    document.addEventListener('keyup', () => { keyDown = false; restore(); }, true);
    window.addEventListener('blur', () => { keyDown = false; });
    document.addEventListener('pointerdown', () => { keyDown = false; }, true);
    new MutationObserver(restore).observe(document.body, { subtree: true, childList: true, attributes: true, attributeFilter: ['disabled'] });
})();
