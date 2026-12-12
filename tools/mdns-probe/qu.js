const dgram = require('dgram');
const dnsPacket = require('dns-packet');
const socket = dgram.createSocket({ type: 'udp4', reuseAddr: true });
socket.on('message', (message, rinfo) => {
  console.log('RESPONSE from', rinfo.address, rinfo.port, message.length);
  try {
    const decoded = dnsPacket.decode(message);
    console.log(JSON.stringify(decoded, null, 2).slice(0, 4000));
  } catch (e) { console.log('decode error', e.message); }
});
socket.bind(0, '192.168.1.22', () => {
  const query = dnsPacket.encode({
    type: 'query',
    id: 0,
    flags: 0,
    questions: [
      { name: '_adb-tls-connect._tcp.local', type: 'PTR', class: 0x8001 },
      { name: '_adb-tls-pairing._tcp.local', type: 'PTR', class: 0x8001 }
    ]
  });
  socket.send(query, 5353, '224.0.0.251');
  console.log('sent QU query', query.length);
});
setTimeout(() => { socket.close(); process.exit(0); }, 5000);