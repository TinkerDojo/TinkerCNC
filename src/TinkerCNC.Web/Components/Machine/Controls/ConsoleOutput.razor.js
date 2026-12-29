// The console's output keeps to its newest line (Components/Machine/ConsolePanel.razor), unless someone scrolled up
// to read: then it stays where it is until they come back to the end. It watches the lines themselves, because their
// number says nothing once the log is full and drops an old line for every new one.
const NEAR = 24; // px from the end that still count as the end

const followed = new WeakMap(); // output → { following }

export function follow(output) {
    if (!output || followed.has(output)) return;
    const state = { following: true };
    followed.set(output, state);
    const keepUp = () => { if (state.following) toEnd(output); };
    output.addEventListener('scroll', () => {
        state.following = output.scrollHeight - output.scrollTop - output.clientHeight < NEAR;
    }, { passive: true });
    new MutationObserver(keepUp).observe(output, { childList: true, subtree: true, characterData: true });
    new ResizeObserver(keepUp).observe(output);
    keepUp();
}

/** To the newest line, wherever one was reading: after a command of one's own. */
export function toNewest(output) {
    if (!output) return;
    const state = followed.get(output);
    if (state) state.following = true;
    toEnd(output);
}

function toEnd(output) {
    output.scrollTop = output.scrollHeight;
}
