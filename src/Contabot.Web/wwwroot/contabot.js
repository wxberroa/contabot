// Contabot · pequeñas ayudas de navegador (tema y atajos). Sin dependencias.
window.contabot = (() => {
    const KEY = 'contabot-theme';
    let handler = null;

    const isDark = () => document.documentElement.dataset.theme !== 'light';

    function toggleTheme() {
        const next = isDark() ? 'light' : 'dark';
        document.documentElement.dataset.theme = next;
        const meta = document.querySelector('meta[name=theme-color]');
        if (meta) meta.content = next === 'light' ? '#F7F8F9' : '#0D1014'; // barra del navegador / app instalada
        try { localStorage.setItem(KEY, next); } catch { /* modo privado: se aplica solo a esta sesión */ }
        return next === 'dark';
    }

    // N = nuevo movimiento · Ctrl/Cmd+K = buscar. Se ignoran al escribir o con un diálogo abierto.
    function registerShortcuts(ref) {
        unregisterShortcuts();
        handler = e => {
            const t = e.target;
            const typing = t && (t.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName));
            const dialogOpen = document.querySelector('.mud-dialog') !== null;

            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
                if (dialogOpen) return;
                e.preventDefault();
                document.getElementById('global-search')?.focus();
            } else if (!typing && !dialogOpen && !e.ctrlKey && !e.metaKey && !e.altKey && e.key.toLowerCase() === 'n') {
                e.preventDefault();
                ref.invokeMethodAsync('OnShortcut', 'new');
            }
        };
        document.addEventListener('keydown', handler);
    }

    function unregisterShortcuts() {
        if (handler) document.removeEventListener('keydown', handler);
        handler = null;
    }

    const locale = () => navigator.language || '';

    // Chat: lleva a la vista lo último que se ha escrito (la pregunta o la respuesta nueva).
    function scrollToEnd(id) {
        const el = document.getElementById(id);
        if (el) el.scrollIntoView({ block: 'end', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
    }

    return { isDark, toggleTheme, registerShortcuts, unregisterShortcuts, locale, scrollToEnd };
})();

// Pantallas de acceso (HTML estático, sin circuito): mostrar/ocultar contraseña y medidor de longitud.
// Se engancha por delegación, así funciona aunque el formulario se vuelva a pintar.
(() => {
    document.addEventListener('click', e => {
        const button = e.target.closest('[data-toggle-password]');
        if (!button) return;
        const input = document.getElementById(button.dataset.togglePassword);
        if (!input) return;
        const show = input.type === 'password';
        input.type = show ? 'text' : 'password';
        button.setAttribute('aria-pressed', String(show));
        button.setAttribute('aria-label', show ? 'Ocultar contraseña' : 'Mostrar contraseña');
        button.dataset.shown = String(show);
    });

    // Nivel por longitud (la política exige 10): una frase larga vale más que símbolos raros.
    document.addEventListener('input', e => {
        const input = e.target.closest('[data-strength]');
        if (!input) return;
        const meter = document.getElementById(input.dataset.strength);
        if (!meter) return;
        const n = input.value.length;
        const level = [1, 10, 14, 18].filter(limit => n >= limit).length;
        meter.dataset.level = String(level);
        const text = ['', 'Muy corta', 'Aceptable', 'Buena', 'Excelente'][level];
        const label = meter.querySelector('b');
        if (label) label.textContent = text;
    });
})();
