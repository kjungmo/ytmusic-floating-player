(() => {
  "use strict";

  const LOCAL_BASE = "http://127.0.0.1:41587";
  const STATE_INTERVAL_MS = 1000;
  const COMMAND_INTERVAL_MS = 600;
  const FORCE_REFRESH_MS = 5000;
  const PAGE_VOLUME_COMMAND_EVENT = "ytmfp:set-volume";
  const PAGE_VOLUME_RESULT_EVENT = "ytmfp:volume-result";
  const PAGE_BRIDGE_READY_EVENT = "ytmfp:bridge-ready";
  const PAGE_BRIDGE_PING_EVENT = "ytmfp:bridge-ping";

  let lastStateSignature = "";
  let lastPostAt = 0;
  let lastCommandId = 0;
  let commandSessionId = "";
  let lastVolumeCommand = null;
  let pageBridgeReady = false;

  const selectors = {
    title: [
      "ytmusic-player-bar yt-formatted-string.title",
      "#player-bar .title",
      ".content-info-wrapper .title"
    ],
    subtitle: [
      "ytmusic-player-bar .subtitle",
      "#player-bar .subtitle",
      ".content-info-wrapper .subtitle"
    ],
    artwork: [
      "ytmusic-player-bar img.image",
      "ytmusic-player-bar img",
      "#player-bar img"
    ],
    previous: [
      "ytmusic-player-bar .previous-button",
      "#left-controls .previous-button",
      "tp-yt-paper-icon-button.previous-button"
    ],
    playpause: [
      "ytmusic-player-bar #play-pause-button",
      "#play-pause-button",
      "tp-yt-paper-icon-button#play-pause-button"
    ],
    next: [
      "ytmusic-player-bar .next-button",
      "#left-controls .next-button",
      "tp-yt-paper-icon-button.next-button"
    ],
    volume: [
      "ytmusic-player-bar #volume-slider",
      "ytmusic-player-bar .volume-slider",
      "ytmusic-player-bar tp-yt-paper-slider",
      "ytmusic-player-bar tp-yt-paper-slider#volume-slider",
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
    playerApi: [
      "#movie_player",
      ".html5-video-player",
      "ytmusic-player",
      "ytmusic-player-bar",
      "ytmusic-app"
    ]
  };

  function parseEventDetail(detail) {
    if (typeof detail === "string") {
      try {
        return JSON.parse(detail);
      } catch (error) {
        return null;
      }
    }

    return detail && typeof detail === "object" ? detail : null;
  }

  function injectPageBridge() {
    window.dispatchEvent(new CustomEvent(PAGE_BRIDGE_PING_EVENT, {
      detail: JSON.stringify({ at: new Date().toISOString() })
    }));

    if (pageBridgeReady) {
      return;
    }

    const bridgeId = "ytmfp-page-bridge";
    if (document.getElementById(bridgeId)) {
      pageBridgeReady = true;
      return;
    }

    try {
      const script = document.createElement("script");
      script.id = bridgeId;
      script.src = chrome.runtime.getURL("page-bridge.js");
      script.onload = () => {
        pageBridgeReady = true;
        script.remove();
      };
      script.onerror = () => {
        pageBridgeReady = false;
      };
      (document.head || document.documentElement).appendChild(script);
    } catch (error) {
      pageBridgeReady = false;
    }
  }

  function sendPageVolumeCommand(volume) {
    injectPageBridge();
    const id = `${Date.now()}-${Math.random().toString(16).slice(2)}`;
    const detail = JSON.stringify({ id, volume });
    lastVolumeCommand = {
      id,
      volume,
      pageBridgeReady,
      pageBridgeSent: true,
      applied: false,
      pending: true,
      updatedAt: new Date().toISOString()
    };

    const dispatch = () => {
      window.dispatchEvent(new CustomEvent(PAGE_VOLUME_COMMAND_EVENT, { detail }));
    };

    dispatch();
    setTimeout(dispatch, 100);
    setTimeout(dispatch, 500);
    setTimeout(() => {
      if (!lastVolumeCommand || lastVolumeCommand.id !== id || !lastVolumeCommand.pending) {
        return;
      }

      lastVolumeCommand = {
        ...lastVolumeCommand,
        bridgeLoadFailed: !pageBridgeReady,
        noPageResult: pageBridgeReady,
        pending: false,
        updatedAt: new Date().toISOString()
      };
      postState();
    }, 1500);
    return true;
  }

  window.addEventListener(PAGE_VOLUME_RESULT_EVENT, (event) => {
    const result = parseEventDetail(event.detail);
    if (!result) {
      return;
    }

    lastVolumeCommand = {
      ...result,
      pageBridgeReady: true,
      pending: false,
      updatedAt: new Date().toISOString()
    };
    setTimeout(postState, 40);
  });

  window.addEventListener(PAGE_BRIDGE_READY_EVENT, () => {
    pageBridgeReady = true;
  });

  function querySelectorDeep(selector) {
    const direct = document.querySelector(selector);
    if (direct) {
      return direct;
    }

    const roots = [document];
    const seen = new Set();

    for (let index = 0; index < roots.length; index += 1) {
      const root = roots[index];
      if (!root || seen.has(root)) {
        continue;
      }
      seen.add(root);

      const match = root.querySelector(selector);
      if (match) {
        return match;
      }

      for (const element of root.querySelectorAll("*")) {
        if (element.shadowRoot) {
          roots.push(element.shadowRoot);
        }
      }
    }

    return null;
  }

  function querySelectorAllDeep(selector) {
    const roots = [document];
    const seenRoots = new Set();
    const seenElements = new Set();
    const results = [];

    for (let index = 0; index < roots.length; index += 1) {
      const root = roots[index];
      if (!root || seenRoots.has(root)) {
        continue;
      }
      seenRoots.add(root);

      for (const element of root.querySelectorAll(selector)) {
        if (!seenElements.has(element)) {
          seenElements.add(element);
          results.push(element);
        }
      }

      for (const element of root.querySelectorAll("*")) {
        if (element.shadowRoot) {
          roots.push(element.shadowRoot);
        }
      }
    }

    return results;
  }

  function firstElement(selectorList) {
    for (const selector of selectorList) {
      const element = querySelectorDeep(selector);
      if (element) {
        return element;
      }
    }
    return null;
  }

  function textFrom(selectorList) {
    const element = firstElement(selectorList);
    return element ? element.textContent.trim().replace(/\s+/g, " ") : "";
  }

  function getMediaSessionState() {
    const mediaSession = navigator.mediaSession;
    const metadata = mediaSession && mediaSession.metadata;

    if (!metadata) {
      return {};
    }

    const artwork = Array.isArray(metadata.artwork) && metadata.artwork.length > 0
      ? chooseBestArtwork(metadata.artwork)
      : "";

    return {
      title: metadata.title || "",
      artist: metadata.artist || metadata.album || "",
      artwork,
      playbackState: mediaSession.playbackState || ""
    };
  }

  function chooseBestArtwork(artworks) {
    const sorted = artworks.slice().sort((a, b) => {
      const aSize = parseArtworkSize(a);
      const bSize = parseArtworkSize(b);
      return aSize - bSize;
    });

    return normalizeArtworkUrl(sorted[sorted.length - 1].src || "");
  }

  function parseArtworkSize(artwork) {
    if (!artwork || !artwork.sizes) {
      return 0;
    }

    const match = String(artwork.sizes).match(/(\d+)\s*x\s*(\d+)/i);
    return match ? Number(match[1]) * Number(match[2]) : 0;
  }

  function normalizeArtworkUrl(url) {
    if (!url) {
      return "";
    }

    return String(url)
      .replace(/=w\d+-h\d+/, "=w512-h512")
      .replace(/-w\d+-h\d+/, "-w512-h512")
      .replace(/=s\d+/, "=s512");
  }

  function getArtwork() {
    const mediaState = getMediaSessionState();
    if (mediaState.artwork) {
      return mediaState.artwork;
    }

    const image = firstElement(selectors.artwork);
    if (!image) {
      return "";
    }

    return normalizeArtworkUrl(image.currentSrc || image.src || "");
  }

  function getMediaElements() {
    return querySelectorAllDeep("video, audio");
  }

  function getPrimaryMediaElement() {
    const media = getMediaElements();
    return media.find((element) => !element.paused) ||
      media.find((element) => element.readyState > 0) ||
      media[0] ||
      null;
  }

  function clampVolumeNumber(value) {
    const number = Number(value);
    if (!Number.isFinite(number)) {
      return null;
    }

    return Math.max(0, Math.min(100, Math.round(number)));
  }

  function parseRawNumber(rawValue) {
    if (rawValue === null || typeof rawValue === "undefined" || rawValue === "") {
      return null;
    }

    const text = String(rawValue).trim();
    const match = text.match(/-?\d+(\.\d+)?/);
    const number = Number(match ? match[0] : text);
    if (!Number.isFinite(number)) {
      return null;
    }

    return number;
  }

  function getVolumeSlider() {
    return firstElement(selectors.volume);
  }

  function getSliderMax(slider) {
    if (!slider) {
      return 100;
    }

    const max = parseRawNumber(slider.max || slider.getAttribute("max") || slider.getAttribute("aria-valuemax"));
    return max !== null && max > 0 ? max : 100;
  }

  function normalizeSliderVolume(slider, rawValue) {
    const number = parseRawNumber(rawValue);
    if (number === null) {
      return null;
    }

    const text = String(rawValue).trim();
    if (text.includes("%")) {
      return clampVolumeNumber(number);
    }

    const max = getSliderMax(slider);
    if (max > 0 && max <= 1) {
      return clampVolumeNumber(number * 100);
    }

    return clampVolumeNumber(number);
  }

  function readVolumeFromSlider(slider) {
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

  function getPlayerApiObjects() {
    const seen = new Set();
    const apis = [];
    for (const selector of selectors.playerApi) {
      for (const element of querySelectorAllDeep(selector)) {
        const candidates = [
          element,
          element.playerApi,
          element.playerApi_,
          element.player,
          element.player_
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

  function readVolumeFromPlayerApi() {
    for (const api of getPlayerApiObjects()) {
      try {
        if (typeof api.getVolume === "function") {
          const volume = clampVolumeNumber(api.getVolume());
          if (volume !== null) {
            if (typeof api.isMuted === "function" && api.isMuted()) {
              return 0;
            }
            return volume;
          }
        }
      } catch (error) {
        // Keep trying other player API candidates.
      }
    }

    return null;
  }

  function readVolume() {
    const sliderVolume = readVolumeFromSlider(getVolumeSlider());
    if (sliderVolume !== null) {
      return sliderVolume;
    }

    const apiVolume = readVolumeFromPlayerApi();
    if (apiVolume !== null) {
      return apiVolume;
    }

    const media = getPrimaryMediaElement();
    if (media && typeof media.volume === "number") {
      return clampVolumeNumber(media.muted ? 0 : media.volume * 100);
    }

    return null;
  }

  function sliderValueForVolume(slider, volume) {
    if (!slider) {
      return volume;
    }

    const max = getSliderMax(slider);
    return max > 0 && max <= 1 ? volume / 100 : volume;
  }

  function setNativeInputValue(input, value) {
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set;
    setter.call(input, String(value));
  }

  function setSliderVolume(volume) {
    const slider = getVolumeSlider();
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
      slider.dispatchEvent(new Event("input", { bubbles: true, composed: true }));
      slider.dispatchEvent(new Event("change", { bubbles: true, composed: true }));
      slider.dispatchEvent(new CustomEvent("immediate-value-change", {
        bubbles: true,
        composed: true,
        detail: { value: sliderValue }
      }));
      slider.dispatchEvent(new CustomEvent("value-change", {
        bubbles: true,
        composed: true,
        detail: { value: sliderValue }
      }));
      slider.dispatchEvent(new CustomEvent("iron-change", {
        bubbles: true,
        composed: true,
        detail: { value: sliderValue }
      }));
      return true;
    } catch (error) {
      return false;
    }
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
      // Storage is only a persistence hint; direct media volume is the real control path.
    }
  }

  function setMediaVolume(volume) {
    const media = getMediaElements();
    if (media.length === 0) {
      return false;
    }

    const normalized = volume / 100;
    for (const element of media) {
      element.volume = normalized;
      element.muted = volume === 0;
      element.defaultMuted = volume === 0;
      element.dispatchEvent(new Event("volumechange", { bubbles: true }));
    }

    return true;
  }

  function setPlayerApiVolume(volume) {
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
        // Keep trying other player API candidates.
      }
    }

    return applied;
  }

  function applyVolumeOnce(volume) {
    rememberYoutubeVolume(volume);
    const apiUpdated = setPlayerApiVolume(volume);
    const sliderUpdated = setSliderVolume(volume);
    const mediaUpdated = setMediaVolume(volume);
    const readBack = readVolume();
    lastVolumeCommand = {
      volume,
      readBack,
      apiFound: getPlayerApiObjects().length > 0,
      apiUpdated,
      mediaCount: getMediaElements().length,
      sliderFound: Boolean(getVolumeSlider()),
      sliderValue: readVolumeFromSlider(getVolumeSlider()),
      applied: apiUpdated || mediaUpdated || sliderUpdated,
      updatedAt: new Date().toISOString()
    };
    return lastVolumeCommand.applied;
  }

  function setVolume(rawVolume) {
    const volume = clampVolumeNumber(rawVolume);
    if (volume === null) {
      return false;
    }

    const pageCommandSent = sendPageVolumeCommand(volume);

    if (pageCommandSent) {
      setTimeout(postState, 90);
      setTimeout(postState, 700);
      return true;
    }

    return false;
  }

  function cleanText(value) {
    return (value || "").trim().replace(/\s+/g, " ");
  }

  function textFromWithin(root, selectorList) {
    for (const selector of selectorList) {
      const element = root.querySelector(selector);
      const text = element ? cleanText(element.textContent) : "";
      if (text) {
        return text;
      }
    }

    return "";
  }

  function isVisibleElement(element) {
    const rect = element.getBoundingClientRect();
    return rect.width > 0 && rect.height > 0;
  }

  function collectQueueItems() {
    const selectors = [
      "ytmusic-player-queue-item",
      "ytmusic-player-page ytmusic-responsive-list-item-renderer",
      "ytmusic-queue ytmusic-responsive-list-item-renderer",
      "#queue ytmusic-responsive-list-item-renderer"
    ];
    const seen = new Set();
    const items = [];

    for (const selector of selectors) {
      for (const item of document.querySelectorAll(selector)) {
        if (seen.has(item) || !isVisibleElement(item)) {
          continue;
        }

        seen.add(item);
        items.push(item);
      }
    }

    return items;
  }

  function queueItemTitle(item) {
    return textFromWithin(item, [
      ".song-title",
      "#video-title",
      "yt-formatted-string.title",
      ".title",
      ".fixed-column yt-formatted-string",
      "yt-formatted-string"
    ]);
  }

  function queueItemArtist(item) {
    const artist = textFromWithin(item, [
      ".byline",
      ".subtitle",
      ".secondary-flex-columns yt-formatted-string",
      ".flex-column yt-formatted-string:not(.title)",
      "yt-formatted-string.subtitle"
    ]);

    if (artist) {
      return artist;
    }

    const title = queueItemTitle(item);
    const text = cleanText(item.textContent);
    return title && text.startsWith(title) ? cleanText(text.slice(title.length)) : "";
  }

  function isCurrentQueueItem(item, currentTitle) {
    const playState = (item.getAttribute("play-button-state") || "").toLowerCase();
    if (
      item.hasAttribute("selected") ||
      item.getAttribute("aria-selected") === "true" ||
      playState === "playing" ||
      playState === "paused" ||
      item.classList.contains("selected")
    ) {
      return true;
    }

    const title = queueItemTitle(item);
    return Boolean(title && currentTitle && title === currentTitle);
  }

  function readNextTrack(currentTitle) {
    const items = collectQueueItems();
    if (items.length === 0) {
      return { title: "", artist: "" };
    }

    let currentIndex = items.findIndex((item) => isCurrentQueueItem(item, currentTitle));
    if (currentIndex < 0 && currentTitle) {
      currentIndex = items.findIndex((item) => queueItemTitle(item).includes(currentTitle));
    }

    if (currentIndex < 0 || currentIndex + 1 >= items.length) {
      return { title: "", artist: "" };
    }

    const nextItem = items[currentIndex + 1];
    return {
      title: queueItemTitle(nextItem),
      artist: queueItemArtist(nextItem)
    };
  }

  function getButtonState() {
    const button = firstElement(selectors.playpause);
    const mediaState = getMediaSessionState();

    if (mediaState.playbackState === "playing") {
      return true;
    }

    if (mediaState.playbackState === "paused") {
      return false;
    }

    if (!button) {
      return false;
    }

    const label = [
      button.getAttribute("title"),
      button.getAttribute("aria-label"),
      button.getAttribute("aria-pressed")
    ].filter(Boolean).join(" ").toLowerCase();

    return label.includes("pause") || label.includes("일시중지");
  }

  function readState() {
    const mediaState = getMediaSessionState();
    const title = mediaState.title || textFrom(selectors.title);
    const artist = mediaState.artist || textFrom(selectors.subtitle);
    const nextTrack = readNextTrack(title);

    return {
      title,
      artist,
      nextTitle: nextTrack.title,
      nextArtist: nextTrack.artist,
      artwork: getArtwork(),
      isPlaying: getButtonState(),
      volume: readVolume(),
      volumeCommand: lastVolumeCommand,
      playbackState: mediaState.playbackState || "",
      url: location.href,
      updatedAt: new Date().toISOString()
    };
  }

  async function postState() {
    const state = readState();
    const signature = JSON.stringify({
      title: state.title,
      artist: state.artist,
      nextTitle: state.nextTitle,
      nextArtist: state.nextArtist,
      artwork: state.artwork,
      isPlaying: state.isPlaying,
      volume: state.volume,
      volumeCommand: state.volumeCommand,
      playbackState: state.playbackState
    });
    const now = Date.now();

    if (signature === lastStateSignature && now - lastPostAt < FORCE_REFRESH_MS) {
      return;
    }

    lastStateSignature = signature;
    lastPostAt = now;

    try {
      await fetch(`${LOCAL_BASE}/state`, {
        method: "POST",
        headers: {
          "Content-Type": "application/json"
        },
        body: JSON.stringify(state),
        cache: "no-store"
      });
    } catch (error) {
      // The local app may not be running yet.
    }
  }

  function fallbackButtonByLabel(command) {
    const labels = {
      previous: ["previous", "prev", "이전"],
      playpause: ["play", "pause", "일시중지", "재생"],
      next: ["next", "다음"]
    }[command] || [];

    const candidates = Array.from(document.querySelectorAll("button, tp-yt-paper-icon-button, yt-icon-button"));
    return candidates.find((element) => {
      const label = [
        element.getAttribute("title"),
        element.getAttribute("aria-label"),
        element.textContent
      ].filter(Boolean).join(" ").toLowerCase();

      return labels.some((word) => label.includes(word));
    }) || null;
  }

  function runCommand(command) {
    if (String(command || "").startsWith("volume:")) {
      setVolume(String(command).slice("volume:".length));
      return;
    }

    const normalized = command === "prev" ? "previous" : command;
    const button = firstElement(selectors[normalized] || []) || fallbackButtonByLabel(normalized);

    if (button) {
      button.click();
      setTimeout(postState, 250);
    }
  }

  async function pollCommand() {
    try {
      const response = await fetch(`${LOCAL_BASE}/commands?lastId=${lastCommandId}`, {
        method: "GET",
        cache: "no-store"
      });

      if (!response.ok) {
        return;
      }

      const payload = await response.json();
      if (payload.sessionId && payload.sessionId !== commandSessionId) {
        commandSessionId = payload.sessionId;
        lastCommandId = 0;
      }

      if (typeof payload.id === "number" && payload.id > lastCommandId) {
        lastCommandId = payload.id;
      }

      if (payload.command) {
        runCommand(payload.command);
      }
    } catch (error) {
      // The local app may not be running yet.
    }
  }

  setInterval(postState, STATE_INTERVAL_MS);
  setInterval(pollCommand, COMMAND_INTERVAL_MS);
  postState();
  pollCommand();
})();
