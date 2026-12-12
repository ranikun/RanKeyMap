const dgram = require('dgram');
const dnsPacket = require('dns-packet');
const socket = dgram.createSocket('udp4');
socket.on('message', (msg, rinfo) => {
  console.log('RESPONSE', rinfo.address, rinfo.port, msg.length);
  try {
    const d = dnsPacket.decode(msg);
    console.log(JSON.stringify({ answers: d.answers, additionals: d.additionals }, null, 2).slice(0, 6000));
  } catch (e) { console.log('decode error', e.message); }
});
const query = dnsPacket.encode({
  type: 'query', id: 0, flags: 0,
  questions: [{ name: '_adb-tls-connect._tcp.local', type: 'PTR', class: 'IN' }]
});
socket.bind(0, '192.168.1.22', () => {
  socket.send(query, 5353, '192.168.1.23');
  console.log('sent unicast', query.length);
});
setTimeout(() => { socket.close(); process.exit(0); }, 4000);