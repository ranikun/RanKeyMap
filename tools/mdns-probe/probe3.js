const mdns = require('multicast-dns')({ interface: '192.168.1.22', reuseAddr: true });
const seen = new Set();
mdns.on('response', (packet) => {
  const text = JSON.stringify(packet);
  if (seen.has(text)) return;
  seen.add(text);
  console.log('RESPONSE', text);
});
mdns.on('error', (error) => console.error('ERROR', error));
mdns.query([
  { name: '_services._dns-sd._udp.local', type: 'PTR' },
  { name: '_adb-tls-connect._tcp.local', type: 'PTR' },
  { name: '_adb-tls-pairing._tcp.local', type: 'PTR' },
  { name: '_adb._tcp.local', type: 'PTR' }
], 'IN');
setTimeout(() => { mdns.destroy(); process.exit(0); }, 6000);
