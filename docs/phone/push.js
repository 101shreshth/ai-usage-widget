// Shows what the PC says while the page is closed: see src/AiUsage/PhonePush.cs. Runs by itself, and keeps nothing.
'use strict';
addEventListener('install', () => skipWaiting());
addEventListener('activate', e => e.waitUntil(clients.claim()));
addEventListener('push', e => e.waitUntil(show(e.data)));
addEventListener('notificationclick', e => { e.notification.close(); e.waitUntil(open()); });

async function show(data) {
  let m = {};
  try { m = data.json(); } catch { /* shown all the same: a phone that is told something and sees nothing stops listening */ }
  // An iPhone keeps the older one of the same kind beside the new one.
  try { if (m.tag) for (const n of await registration.getNotifications({ tag: m.tag })) n.close(); } catch { /* then both stay */ }
  await registration.showNotification(m.title || 'AI usage', { body: m.text || 'Open it to see what is new.', icon: 'icon-192.png', ...(m.tag ? { tag: m.tag } : {}) });
}
async function open() {
  const [page] = await clients.matchAll({ type: 'window', includeUncontrolled: true });
  return page ? page.focus() : clients.openWindow('./');
}
