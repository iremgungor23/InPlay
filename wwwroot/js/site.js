// InPlay – small progressive enhancements (pages also work without JS where possible)
(function () {
  "use strict";
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));

  // ---------- mobile sidebar
  $$("[data-toggle-sidebar]").forEach(b => b.addEventListener("click", () => $(".sidebar")?.classList.toggle("open")));
  document.addEventListener("click", e => {
    const sb = $(".sidebar");
    if (sb?.classList.contains("open") && !sb.contains(e.target) && !e.target.closest("[data-toggle-sidebar]")) sb.classList.remove("open");
  });

  // ---------- toast auto hide
  $$(".toast-x").forEach(t => {
    setTimeout(() => { t.style.transition = "opacity .3s"; t.style.opacity = "0"; setTimeout(() => t.remove(), 320); }, 5000);
    t.querySelector("[data-close]")?.addEventListener("click", () => t.remove());
  });

  // ---------- multi select (sports)
  $$(".multi").forEach(m => {
    const toggle = m.querySelector(".multi-toggle");
    const summary = m.querySelector("[data-summary]");
    const boxes = $$("input[type=checkbox]", m);
    const allLabel = m.dataset.allLabel || "All sports";
    const update = () => {
      const checked = boxes.filter(b => b.checked);
      if (!summary) return;
      if (checked.length === 0) summary.textContent = m.dataset.emptyLabel || allLabel;
      else if (checked.length <= 2 && m.dataset.names !== "false") summary.textContent = checked.map(b => b.dataset.name).join(", ");
      else summary.textContent = checked.length + " selected";
      const cnt = m.querySelector("[data-count]");
      if (cnt) cnt.textContent = checked.length ? checked.length + " selected" : "";
    };
    toggle?.addEventListener("click", e => { e.preventDefault(); m.classList.toggle("open"); });
    boxes.forEach(b => b.addEventListener("change", update));
    m.querySelector("[data-select-all]")?.addEventListener("click", e => { e.preventDefault(); boxes.forEach(b => b.checked = true); update(); });
    m.querySelector("[data-clear]")?.addEventListener("click", e => { e.preventDefault(); boxes.forEach(b => b.checked = false); update(); });
    m.querySelector("[data-done]")?.addEventListener("click", e => { if (!m.dataset.submit) { e.preventDefault(); m.classList.remove("open"); } });
    document.addEventListener("click", e => { if (!m.contains(e.target)) m.classList.remove("open"); });
    update();
  });

  // ---------- confirm dialogs (Figma: Confirm Dialog component)
  const modalEl = $("#confirmModal");
  let pendingForm = null;
  if (modalEl && window.bootstrap) {
    const modal = new bootstrap.Modal(modalEl);
    document.addEventListener("click", e => {
      const btn = e.target.closest("[data-confirm]");
      if (!btn) return;
      e.preventDefault();
      pendingForm = btn.form || btn.closest("form");
      $("#confirmTitle").textContent = btn.dataset.confirm;
      $("#confirmText").textContent = btn.dataset.confirmText || "";
      const ok = $("#confirmOk");
      ok.textContent = btn.dataset.confirmBtn || "Confirm";
      ok.className = "btn-x " + (btn.dataset.confirmStyle === "dark" ? "btn-dark-x" : "btn-danger-x");
      modal.show();
    });
    $("#confirmOk")?.addEventListener("click", () => { modal.hide(); pendingForm?.submit(); });
  }

  // ---------- capacity stepper
  $$(".stepper").forEach(s => {
    const input = s.querySelector("input");
    s.querySelectorAll("[data-step]").forEach(b => b.addEventListener("click", e => {
      e.preventDefault();
      const v = (parseInt(input.value, 10) || 0) + parseInt(b.dataset.step, 10);
      input.value = Math.max(0, Math.min(100, v));
    }));
  });

  // ---------- character counter
  $$("textarea[data-counter]").forEach(t => {
    const out = document.getElementById(t.dataset.counter);
    const max = parseInt(t.getAttribute("maxlength") || "300", 10);
    const upd = () => { if (out) out.textContent = `${t.value.length}/${max}`; };
    t.addEventListener("input", upd); upd();
  });

  // ---------- segmented radio → show/hide blocks (e.g. on/off campus, shared capacity)
  $$("[data-show-when]").forEach(block => {
    const [name, value] = block.dataset.showWhen.split("=");
    const radios = $$(`input[name="${name}"]`);
    if (!radios.length) return;
    const upd = () => { const c = radios.find(r => r.checked); block.style.display = c && c.value === value ? "" : "none"; };
    radios.forEach(r => r.addEventListener("change", upd)); upd();
  });

  // ---------- Create/Edit activity: live facility availability
  const af = $("#activityForm");
  if (af) {
    const out = $("#facilityCheck");
    const check = async () => {
      const off = af.querySelector('[name="IsOffCampus"]')?.value === "true";
      const fac = af.querySelector('[name="FacilityId"]')?.value;
      const date = af.querySelector('[name="Date"]')?.value;
      const start = af.querySelector('[name="StartTime"]')?.value;
      const dur = af.querySelector('[name="DurationMinutes"]')?.value;
      const aid = af.querySelector('[name="ActivityId"]')?.value || "";
      if (!out) return;
      if (off || !fac || !date || !start || !dur) { out.textContent = ""; return; }
      try {
        const res = await fetch(`/Activities/CheckFacility?facilityId=${fac}&date=${date}&start=${start}&duration=${dur}&activityId=${aid === "0" ? "" : aid}`);
        const j = await res.json();
        out.className = j.ok ? "ok-text" : "err-text";
        out.textContent = (j.ok ? "✓ " : "") + j.message;
      } catch { out.textContent = ""; }
    };
    ["FacilityId", "Date", "StartTime", "DurationMinutes", "IsOffCampus"].forEach(n =>
      $$(`[name="${n}"]`, af).forEach(el => el.addEventListener("change", check)));
  }

  // ---------- address suggestions for off-campus activities (Photon geocoder, OpenStreetMap data – free, no API key)
  //            Photon: https://photon.komoot.io – fair use, so we ask only after 3+ letters and 300 ms without typing.
  $$("[data-place-search]").forEach(box => {
    const input = box.querySelector("input.input-x");
    const lat = box.querySelector("[data-lat]");
    const lng = box.querySelector("[data-lng]");
    const list = box.querySelector(".place-list");
    const hint = box.parentElement.querySelector("[data-place-hint]");
    const hintText = { none: "Pick a suggestion to add a Google Maps link, or type the address yourself.",
                       pinned: "✓ Location pinned – participants get a Google Maps link." };
    let timer = null, ctrl = null, items = [], active = -1;

    const label = p => {
      const street = [p.street, p.housenumber].filter(Boolean).join(" ");
      const parts = [p.name, street, p.district || p.locality, p.city, p.state].filter(Boolean);
      return [...new Set(parts)].join(", ");                         // drop repeats ("Şile, Şile")
    };
    const close = () => { list.hidden = true; input.setAttribute("aria-expanded", "false"); active = -1; };
    const highlight = i => {
      active = i;
      $$("li[data-i]", list).forEach(li => li.classList.toggle("active", +li.dataset.i === i));
    };
    const choose = i => {
      const it = items[i]; if (!it) return;
      input.value = it.text.slice(0, 160);
      lat.value = it.lat; lng.value = it.lng;
      if (hint) hint.textContent = hintText.pinned;
      close();
    };
    const render = () => {
      list.innerHTML = "";
      if (!items.length) { close(); return; }
      items.forEach((it, i) => {
        const li = document.createElement("li");
        li.dataset.i = i; li.setAttribute("role", "option");
        li.innerHTML = '<i class="bi bi-geo-alt"></i> ';
        li.append(it.text);
        li.addEventListener("mousedown", e => { e.preventDefault(); choose(i); });   // before the input loses focus
        list.append(li);
      });
      const credit = document.createElement("li");
      credit.className = "place-credit";
      credit.textContent = "Search by Photon · © OpenStreetMap contributors";
      list.append(credit);
      list.hidden = false; input.setAttribute("aria-expanded", "true");
    };
    const search = async text => {
      ctrl?.abort(); ctrl = new AbortController();
      try {
        // lat/lon = Işık University Şile Campus → nearby places come first
        const url = `https://photon.komoot.io/api/?q=${encodeURIComponent(text)}&limit=5&lat=41.17&lon=29.61`;
        const data = await (await fetch(url, { signal: ctrl.signal })).json();
        items = (data.features || []).map(f => ({
          text: label(f.properties || {}),
          lng: f.geometry.coordinates[0],                            // Photon gives [longitude, latitude]!
          lat: f.geometry.coordinates[1]
        })).filter(it => it.text);
        render();
      } catch (e) { if (e.name !== "AbortError") close(); }          // service down → the student just types the address
    };

    input.addEventListener("input", () => {
      lat.value = ""; lng.value = "";                                // typed by hand → no pin any more
      if (hint) hint.textContent = hintText.none;
      clearTimeout(timer);
      const text = input.value.trim();
      if (text.length < 3) { ctrl?.abort(); close(); return; }
      timer = setTimeout(() => search(text), 300);
    });
    input.addEventListener("keydown", e => {
      if (list.hidden) return;
      if (e.key === "ArrowDown") { e.preventDefault(); highlight((active + 1) % items.length); }
      else if (e.key === "ArrowUp") { e.preventDefault(); highlight((active - 1 + items.length) % items.length); }
      else if (e.key === "Enter" && active >= 0) { e.preventDefault(); choose(active); }
      else if (e.key === "Escape") close();
    });
    input.addEventListener("blur", () => setTimeout(close, 150));
  });

  // ---------- show / hide password (eye icon)
  $$("[data-toggle-password]").forEach(btn => btn.addEventListener("click", () => {
    const input = btn.parentElement.querySelector("input");
    const show = input.type === "password";
    input.type = show ? "text" : "password";
    btn.querySelector("i").className = show ? "bi bi-eye-slash" : "bi bi-eye";
    btn.setAttribute("aria-label", show ? "Hide password" : "Show password");
  }));

  // ---------- form validation: our own red messages instead of the browser's bubbles
  //            (Safari/Chrome show them in the computer's language, e.g. "Bu alanı doldurun")
  const fieldMessage = el => {
    const v = el.validity;
    if (el.dataset.msg) return el.dataset.msg;                       // custom text: data-msg="..."
    if (v.valueMissing) return el.type === "checkbox" || el.type === "radio" ? "Please choose an option." :
                               el.tagName === "SELECT" ? "Please choose an option." : "This field is required.";
    if (v.typeMismatch && el.type === "email") return "Enter a valid email address.";
    if (v.tooShort) return `Use at least ${el.minLength} characters.`;
    if (v.tooLong) return `Use at most ${el.maxLength} characters.`;
    if (v.patternMismatch && el.type === "password") return "At least 8 characters and a number.";
    if (v.patternMismatch) return "Please use the requested format.";
    if (v.rangeUnderflow) return `Must be ${el.min} or more.`;
    if (v.rangeOverflow) return `Must be ${el.max} or less.`;
    if (v.badInput) return "Please enter a valid value.";
    return "Please check this field.";
  };
  const fieldBox = el => el.closest(".a-input, .pw-wrap, .input-group, .stepper") || el;
  const clearError = el => {
    const box = fieldBox(el);
    box.classList.remove("is-err", "err"); el.classList.remove("is-err");
    const next = box.nextElementSibling;
    if (next?.classList.contains("field-err")) next.remove();
  };
  const showError = el => {
    clearError(el);
    const box = fieldBox(el);
    if (box.classList.contains("a-input")) box.classList.add("err"); else el.classList.add("is-err");
    const msg = document.createElement("div");
    msg.className = "field-err";
    msg.innerHTML = '<i class="bi bi-exclamation-circle"></i> ';
    msg.append(fieldMessage(el));
    box.after(msg);
  };
  document.addEventListener("invalid", e => {
    const el = e.target;
    e.preventDefault();                                              // no browser bubble
    showError(el);
    const form = el.form;
    // focus the first wrong field only once per submit
    if (form && !form._focused) {
      form._focused = true;
      el.focus({ preventScroll: true });
      el.scrollIntoView({ behavior: "smooth", block: "center" });
      setTimeout(() => form._focused = false, 0);
    }
  }, true);
  ["input", "change"].forEach(t => document.addEventListener(t, e => {
    const el = e.target;
    if (el.willValidate && el.validity?.valid) clearError(el);
  }, true));

  // ---------- open rate modal / delete modal if rendered by the server
  $$(".modal[data-autoshow]").forEach(m => window.bootstrap && new bootstrap.Modal(m).show());
})();
