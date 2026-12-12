const { Bonjour } = require('bonjour-service');
const bonjour = new Bonjour();
const types = ['_adb-tls-connect._tcp', '_adb-tls-pairing._tcp', '_adb._tcp', '_android._tcp'];
const seen = new Set();
for (const type of types) {
  try {
    bonjour.find({ type }, (service) => {
      const key = `${service.type}|${service.name}|${service.host}|${service.port}`;
      if (seen.has(key)) return;
      seen.add(key);
      console.log(JSON.stringify({
        type: service.type,
        name: service.name,
        host: service.host,
        port: service.port,
        addresses: service.addresses,
        txt: service.txt,
        referer: service.referer
      }));
    });
  } catch (error) {
    console.error(type, error.message);
  }
}
setTimeout(() => {
  bonjour.destroy();
  process.exit(0);
}, 7000);
