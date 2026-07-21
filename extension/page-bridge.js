(() => {
  "use strict";

  if (window.__YTMFP_PAGE_BRIDGE__) {
    return;
  }
  window.__YTMFP_PAGE_BRIDGE__ = true;

  const COMMAND_EVENT = "ytmfp:set-volume";
  const RESULT_EVENT = "ytmfp:volume-result";
  const READY_EVENT = "ytmfp:bridge-ready";
  const PING_EVENT = "ytmfp:bridge-ping";

  const selectors = {
    sliders: [
      "ytmusic-player-bar #volume-slider",
      "ytmusic-player-bar .volume-slider",
      "ytmusic-player-bar tp-yt-paper-slider",
      "#volume-slider",
      "tp-yt-paper-slider[aria-label*='Volume']",
      "tp-yt-paper-slider[title*='Volume']",
      "tp-yt-paper-slider[aria-label*='볼륨']",
      "tp-yt-paper-slider[title*='볼륨']",
      "input[type='range'][aria-label*='Volume']",
      "input[type='range'][title*='Volume']",
      "input[type='range'][aria-label*='볼륨']",
      "input[type='range'][title*='볼륨']"
    ],
    playerApis: [
      "#movie_player",
      ".html5-video-player",
      "ytmusic-player",
      "ytmusic-player-bar",
      "ytmusic-app"
    ]
  };

  function clampVolume(value) {
    const number = Number(value);
    if (!Number.isFinite(number)) {
      return null;
    }

    return Math.max(0, Math.min(100, Math.round(number)));
  }

  function parseDetail(detail) {
    if (typeof detail === "string") {
      try {
        return JSON.parse(detail);
      } catch (error) {
        return null;
      }
    }

    return detail && typeof detail === "object" ? detail : null;
  }

  function parseRawNumber(rawValue) {
    if (rawValue === null || typeof rawValue === "undefined" || rawValue === "") {
      return null;
    }

    const text = String(rawValue).trim();
    const match = text.match(/-?\d+(\.\d+)?/);
    const number = Number(match ? match[0] : text);
    return Number.isFinite(number) ? number : null;
  }

  function firstElement(selectorList) {
    for (const selector of selectorList) {
      const element = document.querySelector(selector);
      if (element) {
        return element;
      }
    }

    return null;
  }

  function getSliderMax(slider) {
    if (!slider) {
      return 100;
    }

    const max = parseRawNumber(slider.max || slider.getAttribute("max") || slider.getAttribute("aria-valuemax"));
    return max !== null && max > 0 ? max : 100;
  }

  function sliderValueForVolume(slider, volume) {
    const max = getSliderMax(slider);
    return max > 0 && max <= 1 ? volume / 100 : volume;
  }

  function normalizeSliderVolume(slider, rawValue) {
    const number = parseRawNumber(rawValue);
    if (number === null) {
      return null;
    }

    const text = String(rawValue).trim();
    if (text.includes("%")) {
      return clampVolume(number);
    }

    const max = getSliderMax(slider);
    return clampVolume(max > 0 && max <= 1 ? number * 100 : number);
  }

  function readSliderVolume() {
    const slider = firstElement(selectors.sliders);
    if (!slider) {
      return null;
    }

    const candidates = [
      slider.value,
      slider.immediateValue,
      slider.getAttribute("value"),
      slider.getAttribute("aria-valuenow"),
      slider.getAttribute("aria-valuetext")
    ];

    for (const candidate of candidates) {
      const volume = normalizeSliderVolume(slider, candidate);
      if (volume !== null) {
        return volume;
      }
    }

    return null;
  }

  function setNativeInputValue(input, value) {
    const descriptor = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value");
    if (descriptor && descriptor.set) {
      descriptor.set.call(input, String(value));
    } else {
      input.value = String(value);
    }
  }

  function setSliderVolume(volume) {
    const slider = firstElement(selectors.sliders);
    if (!slider) {
      return false;
    }

    const sliderValue = sliderValueForVolume(slider, volume);
    try {
      if (slider instanceof HTMLInputElement) {
        setNativeInputValue(slider, sliderValue);
      } else if ("value" in slider) {
        slider.value = sliderValue;
      }

      if ("immediateValue" in slider) {
        slider.immediateValue = sliderValue;
      }

      slider.setAttribute("value", String(sliderValue));
      slider.setAttribute("aria-valuenow", String(volume));
      slider.setAttribute("aria-valuetext", `${volume}%`);

      for (const eventName of ["input", "change"]) {
        slider.dispatchEvent(new Event(eventName, { bubbles: true, composed: true }));
      }

      for (const eventName of ["immediate-value-change", "value-change", "iron-change"]) {
        slider.dispatchEvent(new CustomEvent(eventName, {
          bubbles: true,
          composed: true,
          detail: { value: sliderValue }
        }));
      }

      return true;
    } catch (error) {
      return false;
    }
  }

  function getPlayerApiObjects() {
    const seen = new Set();
    const apis = [];

    for (const selector of selectors.playerApis) {
      for (const element of document.querySelectorAll(selector)) {
        const candidates = [
          element,
          element.playerApi,
          element.playerApi_,
          element.player,
          element.player_,
          element.getPlayer && element.getPlayer(),
          element.getPlayerApi && element.getPlayerApi()
        ];

        for (const candidate of candidates) {
          if (candidate && !seen.has(candidate)) {
            seen.add(candidate);
            apis.push(candidate);
          }
        }
      }
    }

    return apis;
  }

  function readApiVolume() {
    for (const api of getPlayerApiObjects()) {
      try {
        if (typeof api.getVolume === "function") {
          const volume = clampVolume(api.getVolume());
          if (volume !== null) {
            if (typeof api.isMuted === "function" && api.isMuted()) {
              return 0;
            }
            return volume;
          }
        }
      } catch (error) {
        // Keep trying other candidates.
      }
    }

    return null;
  }

  function setApiVolume(volume) {
    let applied = false;

    for (const api of getPlayerApiObjects()) {
      try {
        if (typeof api.setVolume === "function") {
          api.setVolume(volume);
          applied = true;
        }

        if (volume === 0) {
          if (typeof api.mute === "function") {
            api.mute();
            applied = true;
          } else if (typeof api.setMuted === "function") {
            api.setMuted(true);
            applied = true;
          }
        } else {
          if (typeof api.unMute === "function") {
            api.unMute();
            applied = true;
          } else if (typeof api.unmute === "function") {
            api.unmute();
            applied = true;
          } else if (typeof api.setMuted === "function") {
            api.setMuted(false);
            applied = true;
          }
        }
      } catch (error) {
        // Keep trying other candidates.
      }
    }

    return applied;
  }

  function mediaElements() {
    return Array.from(document.querySelectorAll("video, audio"));
  }

  function readMediaVolume() {
    const media = mediaElements();
    const active = media.find((element) => !element.paused) ||
      media.find((element) => element.readyState > 0) ||
      media[0];

    if (!active || typeof active.volume !== "number") {
      return null;
    }

    return clampVolume(active.muted ? 0 : active.volume * 100);
  }

  function setMediaVolume(volume) {
    const media = mediaElements();
    if (media.length === 0) {
      return false;
    }

    const normalized = volume / 100;
    const volumeDescriptor = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, "volume");
    const mutedDescriptor = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, "muted");

    for (const element of media) {
      if (volumeDescriptor && volumeDescriptor.set) {
        volumeDescriptor.set.call(element, normalized);
      } else {
        element.volume = normalized;
      }

      if (mutedDescriptor && mutedDescriptor.set) {
        mutedDescriptor.set.call(element, volume === 0);
      } else {
        element.muted = volume === 0;
      }

      element.defaultMuted = volume === 0;
      element.dispatchEvent(new Event("volumechange", { bubbles: true }));
    }

    return true;
  }

  function rememberYoutubeVolume(volume) {
    try {
      const expiration = Date.now() + (365 * 24 * 60 * 60 * 1000);
      localStorage.setItem("yt-player-volume", JSON.stringify({
        data: String(volume),
        expiration,
        creation: Date.now()
      }));
      localStorage.setItem("yt-player-muted", JSON.stringify({
        data: volume === 0 ? "true" : "false",
        expiration,
        creation: Date.now()
      }));
    } catch (error) {
      // Persistence is a hint; direct player updates are what matter.
    }
  }

  function readVolume() {
    return readApiVolume() ?? readSliderVolume() ?? readMediaVolume();
  }

  function applyVolume(volume) {
    rememberYoutubeVolume(volume);
    const apiUpdated = setApiVolume(volume);
    const sliderUpdated = apiUpdated ? false : setSliderVolume(volume);
    const mediaUpdated = apiUpdated || sliderUpdated ? false : setMediaVolume(volume);

    return {
      apiFound: getPlayerApiObjects().length > 0,
      apiUpdated,
      sliderFound: Boolean(firstElement(selectors.sliders)),
      sliderUpdated,
      mediaCount: mediaElements().length,
      mediaUpdated,
      readBack: readVolume(),
      applied: apiUpdated || sliderUpdated || mediaUpdated
    };
  }

  function sendResult(result) {
    window.dispatchEvent(new CustomEvent(RESULT_EVENT, {
      detail: JSON.stringify(result)
    }));
  }

  function announceReady() {
    window.dispatchEvent(new CustomEvent(READY_EVENT, {
      detail: JSON.stringify({
        bridge: "page",
        ready: true,
        mainWorld: true,
        updatedAt: new Date().toISOString()
      })
    }));
  }

  window.addEventListener(PING_EVENT, announceReady);

  window.addEventListener(COMMAND_EVENT, (event) => {
    const payload = parseDetail(event.detail);
    const volume = clampVolume(payload && payload.volume);

    if (!payload || volume === null) {
      return;
    }

    const result = {
      id: payload.id || "",
      volume,
      bridge: "page",
      ...applyVolume(volume),
      updatedAt: new Date().toISOString()
    };

    sendResult(result);
  });

  announceReady();
})();
