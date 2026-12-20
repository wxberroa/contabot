/* Contabot · página de presentación. Sin dependencias, sin peticiones externas.
   Hace cinco cosas: tema claro/oscuro, idioma ES/EN, botones de copiar, aparición al desplazarse y la cifra del patrimonio. */
(function () {
    "use strict";
    var root = document.documentElement;
    var reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    var store = {
        get: function (k) { try { return localStorage.getItem(k); } catch (e) { return null; } },
        set: function (k, v) { try { localStorage.setItem(k, v); } catch (e) { /* modo privado: se ignora */ } }
    };

    /* ---- Tema ---- */
    document.getElementById("theme").addEventListener("click", function () {
        var next = root.getAttribute("data-theme") === "light" ? "dark" : "light";
        root.setAttribute("data-theme", next);
        store.set("contabot-site-theme", next);
        var meta = document.querySelector('meta[name="theme-color"]');
        if (meta) meta.setAttribute("content", next === "light" ? "#F7F8F9" : "#0D1014");
    });

    /* ---- Idioma: el español vive en el HTML; el inglés, en data-en* ---- */
    var langBtn = document.getElementById("lang");
    var pairs = [["data-en", null], ["data-en-alt", "alt"], ["data-en-label", "aria-label"]];
    function setLang(lang) {
        root.setAttribute("lang", lang);
        langBtn.textContent = lang === "es" ? "EN" : "ES";
        pairs.forEach(function (p) {
            document.querySelectorAll("[" + p[0] + "]").forEach(function (el) {
                var esKey = p[0].replace("data-en", "data-es");
                if (!el.hasAttribute(esKey)) el.setAttribute(esKey, p[1] ? (el.getAttribute(p[1]) || "") : el.innerHTML);
                var value = el.getAttribute(lang === "en" ? p[0] : esKey);
                if (p[1]) el.setAttribute(p[1], value); else el.innerHTML = value;
            });
        });
        document.title = lang === "en"
            ? "Contabot · Your household finances, on your own server"
            : "Contabot · Tus finanzas del hogar, en tu propio servidor";
        store.set("contabot-site-lang", lang);
    }
    langBtn.addEventListener("click", function () { setLang(root.getAttribute("lang") === "es" ? "en" : "es"); });
    var saved = store.get("contabot-site-lang");
    var wanted = saved || ((navigator.language || "es").slice(0, 2) === "es" ? "es" : "en");
    if (wanted === "en") setLang("en");

    /* ---- Copiar ---- */
    document.querySelectorAll("[data-copy]").forEach(function (btn) {
        btn.addEventListener("click", function () {
            var text = btn.getAttribute("data-copy");
            var done = function () {
                btn.classList.add("ok");
                var label = btn.querySelector("span");
                var old = label ? label.innerHTML : null;
                if (label) label.textContent = root.getAttribute("lang") === "en" ? "Copied" : "Copiado";
                setTimeout(function () { btn.classList.remove("ok"); if (label) label.innerHTML = old; }, 1600);
            };
            if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).then(done);
            else { var t = document.createElement("textarea"); t.value = text; document.body.appendChild(t); t.select(); document.execCommand("copy"); t.remove(); done(); }
        });
    });

    /* ---- Aparición al desplazarse ---- */
    var items = document.querySelectorAll(".rise");
    if (!("IntersectionObserver" in window) || reduce) { items.forEach(function (el) { el.classList.add("in"); }); }
    else {
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) { if (e.isIntersecting) { e.target.classList.add("in"); io.unobserve(e.target); } });
        }, { threshold: .12, rootMargin: "0px 0px -6% 0px" });
        items.forEach(function (el) { io.observe(el); });
    }

    /* ---- Patrimonio neto: cuenta hasta la cifra (es-DO: coma de millares, punto decimal) ---- */
    var nw = document.getElementById("networth");
    if (nw && !reduce) {
        var target = parseFloat(nw.getAttribute("data-target"));
        var fmt = function (n) { return (nw.getAttribute("data-prefix") || "RD$") + n.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 }); };
        nw.textContent = fmt(0);
        var start = null, dur = 1600;
        var tick = function (ts) {
            if (start === null) start = ts;
            var k = Math.min(1, (ts - start) / dur), eased = 1 - Math.pow(1 - k, 4);
            nw.textContent = fmt(target * eased);
            if (k < 1) requestAnimationFrame(tick);
        };
        setTimeout(function () { requestAnimationFrame(tick); }, 500);
    }
})();
