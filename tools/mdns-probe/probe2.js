const { Bonjour } = require('bonjour-service');
const bonjour = new Bonjour({ interface: '192.168.1.22' });
const seen = new Set();
const queries = [
  { type: 'adb-tls-connect', protocol: 'tcp' },
  { type: 'adb-tls-pairing', protocol: 'tcp' },
  { type: 'adb', protocol: 'tcp' },
  { type: 'android', protocol: 'tcp' },
  { type: 'adb-tls-connect._tcp' },
  { type: '_adb-tls-connect._tcp' }
];
for (const q of queries) {
  try {
    bonjour.find(q, (service) => {
      const key = JSON.stringify(service);
      if (seen.has(key)) return;
      seen.add(key);
      console.log('FOUND', JSON.stringify(q), JSON.stringify(service));
    });
  } catch (error) {
    console.error('ERR', JSON.stringify(q), error.message);
  }
}
setTimeout(() => {
  bonjour.destroy();
  process.exit(0);
}, 10000);
