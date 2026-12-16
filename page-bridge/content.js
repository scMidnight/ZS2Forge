var s = document.createElement('script');
s.src = chrome.runtime.getURL('probe.js');
(document.head || document.documentElement).appendChild(s);