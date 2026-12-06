package io.github.dovecoteescapee.byedpi.hotspot;
import java.io.*;
import java.net.*;

/** Real SOCKS5 UDP/DNS round-trip probe, runnable on Android via app_process. */
public final class ProxyProbe {
    static byte[] read(InputStream in, int count) throws IOException {
        byte[] bytes = new byte[count];
        new DataInputStream(in).readFully(bytes);
        return bytes;
    }
    public static void main(String[] args) throws Exception {
        String host = args.length > 0 ? args[0] : "127.0.0.1";
        int port = args.length > 1 ? Integer.parseInt(args[1]) : 1080;
        try (Socket control = new Socket()) {
            control.connect(new InetSocketAddress(host, port), 3000);
            control.setSoTimeout(5000);
            InputStream in = control.getInputStream();
            OutputStream out = control.getOutputStream();
            out.write(new byte[]{5,1,0});
            byte[] greeting = read(in, 2);
            if (greeting[0] != 5 || greeting[1] != 0) throw new IOException("SOCKS greeting rejected");
            out.write(new byte[]{5,3,0,1,0,0,0,0,0,0});
            byte[] header = read(in, 4);
            if (header[0] != 5 || header[1] != 0) throw new IOException("UDP association rejected: " + header[1]);
            int length = header[3] == 1 ? 4 : header[3] == 4 ? 16 : -1;
            if (length < 0) throw new IOException("Unexpected relay address type");
            InetAddress relay = InetAddress.getByAddress(read(in, length));
            byte[] relayPort = read(in, 2);
            int relayNumber = ((relayPort[0] & 255) << 8) | (relayPort[1] & 255);
            if (relay.isAnyLocalAddress()) relay = InetAddress.getByName(host);
            // DNS A query for example.com, through the native UDP relay and cellular network.
            byte[] dns = new byte[]{0x5a,0x17,1,0,0,1,0,0,0,0,0,0,
                7,'e','x','a','m','p','l','e',3,'c','o','m',0,0,1,0,1};
            ByteArrayOutputStream data = new ByteArrayOutputStream();
            data.write(new byte[]{0,0,0,1,1,1,1,1,0,53}); data.write(dns);
            byte[] request = data.toByteArray();
            try (DatagramSocket udp = new DatagramSocket()) {
                udp.setSoTimeout(5000);
                long start = System.nanoTime();
                udp.send(new DatagramPacket(request, request.length, relay, relayNumber));
                DatagramPacket response = new DatagramPacket(new byte[4096], 4096);
                udp.receive(response);
                byte[] b = response.getData();
                int offset = b[3] == 1 ? 10 : b[3] == 4 ? 22 : -1;
                if (offset < 0 || response.getLength() < offset + 12 || b[offset] != 0x5a || b[offset+1] != 0x17 ||
                    (b[offset+2] & 0x80) == 0 || (b[offset+3] & 15) != 0 ||
                    (((b[offset+6] & 255) << 8) | (b[offset+7] & 255)) == 0)
                    throw new IOException("Invalid DNS reply through SOCKS UDP");
                System.out.printf("PASS SOCKS5 UDP + cellular DNS: %.1f ms, %d bytes%n",
                    (System.nanoTime()-start)/1e6, response.getLength()-offset);
            }
        }
    }
}

