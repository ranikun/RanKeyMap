const mdns = require('multicast-dns')({ interface: '192.168.1.22', reuseAddr: true });
mdns.on('query', (packet, rinfo) => {
  if (packet.questions && packet.questions.some(q => q.name.includes('_adb-tls'))) {
    console.log('QUERY from', rinfo, JSON.stringify(packet.questions));
  }
});
mdns.on('response', (packet, rinfo) => {
  if (packet.answers && packet.answers.some(a => String(a.name).includes('_adb-tls') || String(a.data).includes('_adb-tls'))) {
    console.log('RESPONSE from', rinfo, 'answers', JSON.stringify(packet.answers.map(a => ({name:a.name,type:a.type,data:a.data}))));
  }
});
mdns.query([
  { name: '_adb-tls-connect._tcp.local', type: 'PTR' },
  { name: '_adb-tls-pairing._tcp.local', type: 'PTR' }
], 'IN');
setTimeout(() => { mdns.destroy(); process.exit(0); }, 5000);
