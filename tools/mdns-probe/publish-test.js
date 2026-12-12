const { Bonjour } = require('bonjour-service');
const bonjour = new Bonjour({ interface: '192.168.1.22' });
const service = bonjour.publish({
  name: 'adb-10AF5A06B400729-TEST',
  type: 'adb-tls-connect',
  protocol: 'tcp',
  port: 45671,
  txt: {
    given_name: 'V2408A',
    serial: '10AF5A06B400729',
    api: '37.0',
    name: 'V2408A'
  }
});
console.log('published', service.name, service.fqdn, service.host, service.port);
setTimeout(() => { bonjour.unpublishAll(() => { bonjour.destroy(); process.exit(0); }); }, 30000);