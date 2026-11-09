import { dotnet } from './_framework/dotnet.js'

const is_browser = typeof window != "undefined";
if (!is_browser) throw new Error(`Expected to be running in a browser`);

const dotnetRuntime = await dotnet
    .withDiagnosticTracing(false)
    .withApplicationArgumentsFromQuery()
    .create();

const config = dotnetRuntime.getConfig();

// Avalonia's pointer handling keeps the browser from focusing the app on a click, and it only moves focus itself when
// a focusable control takes it; so clicking the canvas or an empty spot left keys going to <body>, and the app
// never saw them. Focus the app's container on every press that lands outside it, and once it's up.
const host = document.getElementById('out');
host.addEventListener('pointerdown', () => {
    if (!host.contains(document.activeElement))
        host.focus({ preventScroll: true });
}, true);
new MutationObserver((_, observer) => {
    if (host.tabIndex >= 0) {
        observer.disconnect();
        host.focus({ preventScroll: true });
    }
}).observe(host, { attributes: true, attributeFilter: ['tabindex'] });

// Avalonia types the character of each key press itself (and stops the browser typing it). Input methods, like IBus
// and Fcitx on Linux, report keys as "Process" and deliver the text as a plain beforeinput instead, which Avalonia
// ignores, so nothing could be typed. Hand such text to Avalonia as key presses of its characters.
let lastKey = '', lastKeyAt = 0;
document.addEventListener('keydown', e => {
    if (!e.isTrusted)
        return;
    lastKey = e.key;
    lastKeyAt = performance.now();
}, true);
document.addEventListener('beforeinput', e => {
    const input = e.target;
    if (e.inputType !== 'insertText' || e.isComposing || !e.data
        || !(input instanceof HTMLInputElement) || !input.classList.contains('avalonia-input-element'))
        return;
    if (lastKey.length === 1 && performance.now() - lastKeyAt < 100)
        return; // typed from its key press already
    e.preventDefault();
    for (const ch of e.data) {
        input.dispatchEvent(new KeyboardEvent('keydown', { key: ch, bubbles: true, cancelable: true }));
        input.dispatchEvent(new KeyboardEvent('keyup', { key: ch, bubbles: true, cancelable: true }));
    }
}, true);

await dotnetRuntime.runMain(config.mainAssemblyName, [globalThis.location.href]);
