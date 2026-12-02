package com.likhon.brokenmic.protocol

import org.json.JSONObject
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID

object ProtocolConstants {
    const val MAGIC0: Byte = 0x42 // 'B'
    const val MAGIC1: Byte = 0x4D // 'M'
    const val VERSION: Byte = 1
    const val HEADER_SIZE = 16
    const val MAX_PAYLOAD_SIZE = 65536

    const val DEFAULT_DISCOVERY_PORT = 48719
    const val DEFAULT_UDP_PORT = 48720
    const val DEFAULT_TCP_PORT = 48721
    const val DEFAULT_WAKE_PORT = 48722
    const val YIELD_IPC_PORT = 48799

    const val SAMPLE_RATE = 48000
    const val CHANNELS = 1
    const val FRAME_MS = 20
    const val FRAME_SAMPLES = SAMPLE_RATE * FRAME_MS / 1000 // 960

    const val BLE_COMPANY_ID = 0xFFFF
    const val DISCOVERY_MAGIC = "BMIC_DISCOVER_V1"
    const val WAKE_MAGIC = "BMIC_WAKE"
    val RFCOMM_SERVICE_UUID: UUID = UUID.fromString("7b424d49-4300-4e45-5400-42524f4b454e")

    const val TYPE_HELLO: Byte = 1
    const val TYPE_HELLO_ACK: Byte = 2
    const val TYPE_AUDIO_OPUS: Byte = 3
    const val TYPE_AUDIO_PCM: Byte = 4
    const val TYPE_CMD_CAPTURE: Byte = 5
    const val TYPE_STATUS: Byte = 6
    const val TYPE_PING: Byte = 7
    const val TYPE_PONG: Byte = 8
    const val TYPE_GOODBYE: Byte = 9

    const val FLAG_NONE = 0
    const val FLAG_FEC = 0x0001
    const val FLAG_MUTED = 0x0002
    const val FLAG_YIELDED = 0x0004
    const val FLAG_REMOTE = 0x0008
    const val FLAG_PC_WANT_CAPTURE = 0x0010
    const val FLAG_ROLE_ACTIVE = 0x0020
}

data class BmicPacket(
    val type: Byte,
    val flags: Int = 0,
    val seq: Int = 0,
    val timestampMs: Long = android.os.SystemClock.elapsedRealtime(),
    val payload: ByteArray = ByteArray(0)
) {
    fun serialize(): ByteArray {
        val len = payload.size
        require(len <= ProtocolConstants.MAX_PAYLOAD_SIZE) { "Payload exceeds max frame size" }
        val buf = ByteBuffer.allocate(ProtocolConstants.HEADER_SIZE + len).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(ProtocolConstants.MAGIC0)
        buf.put(ProtocolConstants.MAGIC1)
        buf.put(ProtocolConstants.VERSION)
        buf.put(type)
        buf.putShort((flags and 0xFFFF).toShort())
        buf.putShort((seq and 0xFFFF).toShort())
        buf.putInt((timestampMs and 0xFFFFFFFFL).toInt())
        buf.putInt(len)
        if (len > 0) buf.put(payload)
        return buf.array()
    }

    fun payloadAsJson(): JSONObject? = try {
        if (payload.isEmpty()) null else JSONObject(String(payload, Charsets.UTF_8))
    } catch (_: Throwable) {
        null
    }

    companion object {
        fun parse(data: ByteArray, length: Int = data.size): BmicPacket? {
            if (length < ProtocolConstants.HEADER_SIZE) return null
            if (data[0] != ProtocolConstants.MAGIC0 || data[1] != ProtocolConstants.MAGIC1) return null
            if (data[2] != ProtocolConstants.VERSION) return null

            val bb = ByteBuffer.wrap(data, 0, length).order(ByteOrder.LITTLE_ENDIAN)
            bb.position(3)
            val type = bb.get()
            val flags = bb.short.toInt() and 0xFFFF
            val seq = bb.short.toInt() and 0xFFFF
            val ts = bb.int.toLong() and 0xFFFFFFFFL
            val payLen = bb.int
            if (payLen < 0 || payLen > ProtocolConstants.MAX_PAYLOAD_SIZE) return null
            if (length < ProtocolConstants.HEADER_SIZE + payLen) return null

            val pay = if (payLen == 0) ByteArray(0) else data.copyOfRange(ProtocolConstants.HEADER_SIZE, ProtocolConstants.HEADER_SIZE + payLen)
            return BmicPacket(type, flags, seq, ts, pay)
        }

        fun readFromStream(input: InputStream): BmicPacket? {
            val header = ByteArray(ProtocolConstants.HEADER_SIZE)
            if (!readExact(input, header)) return null
            if (header[0] != ProtocolConstants.MAGIC0 || header[1] != ProtocolConstants.MAGIC1 || header[2] != ProtocolConstants.VERSION) {
                return null
            }
            val bb = ByteBuffer.wrap(header).order(ByteOrder.LITTLE_ENDIAN)
            bb.position(3)
            val type = bb.get()
            val flags = bb.short.toInt() and 0xFFFF
            val seq = bb.short.toInt() and 0xFFFF
            val ts = bb.int.toLong() and 0xFFFFFFFFL
            val payLen = bb.int
            if (payLen < 0 || payLen > ProtocolConstants.MAX_PAYLOAD_SIZE) return null

            val payload = if (payLen == 0) ByteArray(0) else ByteArray(payLen)
            if (payLen > 0 && !readExact(input, payload)) return null
            return BmicPacket(type, flags, seq, ts, payload)
        }

        private fun readExact(input: InputStream, buf: ByteArray): Boolean {
            var offset = 0
            while (offset < buf.size) {
                val n = input.read(buf, offset, buf.size - offset)
                if (n <= 0) return false
                offset += n
            }
            return true
        }

        fun createJson(type: Byte, json: JSONObject, seq: Int = 0, flags: Int = 0): BmicPacket =
            BmicPacket(type, flags, seq, android.os.SystemClock.elapsedRealtime(), json.toString().toByteArray(Charsets.UTF_8))

        fun createPing(highResUs: Long, seq: Int = 0): BmicPacket {
            val b = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN).putLong(highResUs).array()
            return BmicPacket(ProtocolConstants.TYPE_PING, 0, seq, android.os.SystemClock.elapsedRealtime(), b)
        }

        fun createPong(pingPayload: ByteArray, seq: Int = 0): BmicPacket =
            BmicPacket(ProtocolConstants.TYPE_PONG, 0, seq, android.os.SystemClock.elapsedRealtime(), pingPayload)
    }
}
