const mdns = require('multicast-dns')({ interface: '192.168.1.22', reuseAddr: true });
mdns.on('response', (packet, rinfo) => {
  console.log('RESPONSE from', rinfo.address, 'size', rinfo.size);
  console.log(JSON.stringify(packet, null, 2));
});
mdns.query([
  { name: '_adb-tls-connect._tcp.local', type: 'PTR' },
  { name: '_adb-tls-pairing._tcp.local', type: 'PTR' }
], 'IN');
setTimeout(() => { mdns.destroy(); process.exit(0); }, 5000);