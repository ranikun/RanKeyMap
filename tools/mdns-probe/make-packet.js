const dnsPacket = require('dns-packet');
const fs = require('fs');
const instance = 'adb-10AF5A06B400729-oTMWnH._adb-tls-connect._tcp.local';
const packet = dnsPacket.encode({
  type: 'response',
  id: 0,
  flags: 0x8400,
  answers: [
    { name: '_adb-tls-connect._tcp.local', type: 'PTR', ttl: 120, class: 'IN', data: instance }
  ],
  additionals: [
    { name: instance, type: 'SRV', ttl: 120, class: 'IN', data: { priority: 0, weight: 0, port: 45671, target: 'Android.local' } },
    { name: instance, type: 'TXT', ttl: 120, class: 'IN', data: [Buffer.from('given_name=V2408A'), Buffer.from('serial=10AF5A06B400729'), Buffer.from('api=37.0'), Buffer.from('name=V2408A')] },
    { name: 'Android.local', type: 'A', ttl: 120, class: 'IN', data: '192.168.1.23' }
  ]
});
fs.writeFileSync('packet.hex', packet.toString('hex'));
console.log(packet.length, packet.toString('hex'));
