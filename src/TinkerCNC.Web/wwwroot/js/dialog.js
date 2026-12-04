// Keyboard handling of a modal dialog (Components/Shared/Dialog.razor): the focus goes to the dialog's first field
// (to the dialog itself on touch screens, where a focused field would bring up the keyboard), stays inside it while
// tabbing, and returns to where it was when the dialog closes. Enter in a one-line field presses the dialog's
// default button, the one marked data-default.

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]):not([type=hidden]), select:not([disabled]), ' +
    'textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
const FIRST_FIELD = 'input:not([type=file]):not([type=checkbox]):not([type=radio]):not([disabled]), textarea:not([disabled])';
const NO_ENTER = ['checkbox', 'radio', 'file', 'button', 'submit', 'range'];

export function attachDialog(dialog) {
    const before = document.activeElement;
    const field = window.matchMedia('(pointer: fine)').matches ? dialog.querySelector(FIRST_FIELD) : null;
    (field ?? dialog).focus();

    let enterDownOn = null; // Enter counts only when it was pressed in the field it is released in

    const onKeyDown = e => {
        if (e.key === 'Enter') enterDownOn = e.target;
        if (e.key !== 'Tab') return;
        const items = [...dialog.querySelectorAll(FOCUSABLE)].filter(el => el.offsetParent !== null);
        if (items.length === 0) {
            e.preventDefault();
            return;
        }
        const first = items[0], last = items[items.length - 1], at = document.activeElement;
        if (e.shiftKey && (at === first || at === dialog)) {
            e.preventDefault();
            last.focus();
        } else if (!e.shiftKey && at === last) {
            e.preventDefault();
            first.focus();
        }
    };

    // On key-up the field has already reported what was typed (its change event), so the button acts on that.
    const onKeyUp = e => {
        if (e.key !== 'Enter') return;
        const pressedOn = enterDownOn;
        enterDownOn = null;
        const field = e.target;
        if (pressedOn !== field || e.isComposing || !(field instanceof HTMLInputElement) || NO_ENTER.includes(field.type)) return;
        dialog.querySelector('[data-default]:not([disabled])')?.click();
    };

    dialog.addEventListener('keydown', onKeyDown);
    dialog.addEventListener('keyup', onKeyUp);

    return {
        dispose() {
            dialog.removeEventListener('keydown', onKeyDown);
            dialog.removeEventListener('keyup', onKeyUp);
            if (before instanceof HTMLElement && document.contains(before)) before.focus();
        },
    };
}
