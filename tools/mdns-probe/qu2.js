const dgram = require('dgram');
const dnsPacket = require('dns-packet');
const socket = dgram.createSocket({ type: 'udp4', reuseAddr: true });
socket.on('message', (message, rinfo) => {
  console.log('RESPONSE from', rinfo.address, rinfo.port, message.length);
  try {
    const decoded = dnsPacket.decode(message);
    const matches = (decoded.answers || []).filter(a => String(a.name).includes('_adb-tls'));
    if (matches.length) console.log(JSON.stringify(matches, null, 2).slice(0, 4000));
  } catch (e) { console.log('decode error', e.message); }
});
socket.bind(0, '192.168.1.22', () => {
  for (const type of ['_adb-tls-connect._tcp.local', '_adb-tls-pairing._tcp.local']) {
    const query = dnsPacket.encode({
      type: 'query',
      id: 0,
      flags: 0,
      questions: [{ name: type, type: 'PTR', class: 'IN' }]
    });
    // Set QU (unicast response) in the question class (last two bytes).
    query[query.length - 2] = 0x80;
    query[query.length - 1] = 0x01;
    socket.send(query, 5353, '224.0.0.251');
    console.log('sent QU query', type, query.length);
  }
});
setTimeout(() => { socket.close(); process.exit(0); }, 5000);