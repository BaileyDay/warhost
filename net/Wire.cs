using System;
using System.Text;

namespace Warhost.Net
{
    /// <summary>
    /// Builds messages. Everything on the wire is little-endian, and every message is a
    /// frame: four bytes of length, then that many bytes, the first of which says what
    /// kind of message it is.
    /// </summary>
    public sealed class ByteWriter
    {
        private byte[] _data;
        private int _length;
        private int _frameStart = -1;

        public ByteWriter(int capacity = 256)
        {
            _data = new byte[capacity < 16 ? 16 : capacity];
        }

        public byte[] Data { get { return _data; } }
        public int Length { get { return _length; } }

        public void Clear()
        {
            _length = 0;
            _frameStart = -1;
        }

        private void Room(int more)
        {
            if (_length + more <= _data.Length) return;
            int size = _data.Length * 2;
            while (size < _length + more) size *= 2;
            Array.Resize(ref _data, size);
        }

        public void Byte(byte value)
        {
            Room(1);
            _data[_length++] = value;
        }

        public void Bool(bool value)
        {
            Byte(value ? (byte)1 : (byte)0);
        }

        public void U16(ushort value)
        {
            Room(2);
            _data[_length++] = (byte)value;
            _data[_length++] = (byte)(value >> 8);
        }

        public void I32(int value)
        {
            U32((uint)value);
        }

        public void U32(uint value)
        {
            Room(4);
            _data[_length++] = (byte)value;
            _data[_length++] = (byte)(value >> 8);
            _data[_length++] = (byte)(value >> 16);
            _data[_length++] = (byte)(value >> 24);
        }

        public void U64(ulong value)
        {
            U32((uint)value);
            U32((uint)(value >> 32));
        }

        /// <summary>A whole number in as few bytes as it needs: seven bits a byte, low bits first.</summary>
        public void VarUInt(uint value)
        {
            while (value >= 0x80)
            {
                Byte((byte)(value | 0x80));
                value >>= 7;
            }
            Byte((byte)value);
        }

        /// <summary>Two bytes of length, then UTF-8.</summary>
        public void String(string text)
        {
            int bytes = Encoding.UTF8.GetByteCount(text);
            if (bytes > ushort.MaxValue) throw new ArgumentException("text too long for the wire");
            U16((ushort)bytes);
            Room(bytes);
            Encoding.UTF8.GetBytes(text, 0, text.Length, _data, _length);
            _length += bytes;
        }

        public void Bytes(byte[] source, int offset, int count)
        {
            Room(count);
            Buffer.BlockCopy(source, offset, _data, _length, count);
            _length += count;
        }

        /// <summary>Starts a message. Finish it with <see cref="EndFrame"/>.</summary>
        public void BeginFrame(Msg type)
        {
            _frameStart = _length;
            U32(0);
            Byte((byte)type);
        }

        public void EndFrame()
        {
            int body = _length - _frameStart - 4;
            _data[_frameStart] = (byte)body;
            _data[_frameStart + 1] = (byte)(body >> 8);
            _data[_frameStart + 2] = (byte)(body >> 16);
            _data[_frameStart + 3] = (byte)(body >> 24);
            _frameStart = -1;
        }
    }

    /// <summary>
    /// Reads a message. It never throws on bad input: reading past the end sets
    /// <see cref="Failed"/> and returns zeros, and whoever is decoding checks that once
    /// at the end. A message that fails is a reason to drop the connection.
    /// </summary>
    public struct ByteReader
    {
        private readonly byte[] _data;
        private int _at;
        private readonly int _end;

        public ByteReader(byte[] data, int offset, int count)
        {
            _data = data;
            _at = offset;
            _end = offset + count;
            Failed = false;
        }

        public bool Failed { get; private set; }
        public int Remaining { get { return _end - _at; } }

        /// <summary>For a decoder that has read something it cannot accept.</summary>
        public void Fail()
        {
            Failed = true;
        }

        private bool Have(int count)
        {
            if (!Failed && count >= 0 && _end - _at >= count) return true;
            Failed = true;
            return false;
        }

        public byte Byte()
        {
            return Have(1) ? _data[_at++] : (byte)0;
        }

        public bool Bool()
        {
            return Byte() != 0;
        }

        public ushort U16()
        {
            if (!Have(2)) return 0;
            ushort value = (ushort)(_data[_at] | _data[_at + 1] << 8);
            _at += 2;
            return value;
        }

        public int I32()
        {
            return (int)U32();
        }

        public uint U32()
        {
            if (!Have(4)) return 0;
            uint value = (uint)(_data[_at] | _data[_at + 1] << 8 | _data[_at + 2] << 16 | _data[_at + 3] << 24);
            _at += 4;
            return value;
        }

        public ulong U64()
        {
            ulong low = U32();
            return low | (ulong)U32() << 32;
        }

        public uint VarUInt()
        {
            uint value = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte b = Byte();
                if (Failed) return 0;
                value |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return value;
            }
            Failed = true;          // more than five bytes is not a number we wrote
            return 0;
        }

        /// <summary>A string of at most <paramref name="maxBytes"/> bytes. Longer, or not UTF-8, fails.</summary>
        public string String(int maxBytes)
        {
            int bytes = U16();
            if (bytes > maxBytes || !Have(bytes))
            {
                Failed = true;
                return "";
            }
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(_data, _at, bytes);
            }
            catch (ArgumentException)
            {
                Failed = true;
                return "";
            }
            _at += bytes;
            return text;
        }
    }

    /// <summary>
    /// Turns the bytes a connection delivers, in whatever pieces they arrive, back into
    /// whole messages.
    /// </summary>
    public sealed class FrameReader
    {
        private byte[] _data = new byte[4096];
        private int _start, _end;
        private readonly int _maxFrame;

        public FrameReader(int maxFrame)
        {
            _maxFrame = maxFrame;
        }

        /// <summary>The other end sent a frame longer than allowed, or of no length. Drop the connection.</summary>
        public bool Broken { get; private set; }

        public void Append(byte[] source, int offset, int count)
        {
            if (count <= 0 || Broken) return;
            if (_start > 0 && _start == _end) _start = _end = 0;
            if (_end + count > _data.Length)
            {
                int held = _end - _start;
                if (held + count > _data.Length)
                {
                    int size = _data.Length * 2;
                    while (size < held + count) size *= 2;
                    byte[] bigger = new byte[size];
                    Buffer.BlockCopy(_data, _start, bigger, 0, held);
                    _data = bigger;
                }
                else
                {
                    Buffer.BlockCopy(_data, _start, _data, 0, held);
                }
                _start = 0;
                _end = held;
            }
            Buffer.BlockCopy(source, offset, _data, _end, count);
            _end += count;
        }

        /// <summary>
        /// The next whole message, if one has arrived. The reader it hands back looks
        /// into this object's own buffer: finish with it before calling Append again.
        /// </summary>
        public bool TryRead(out Msg type, out ByteReader body)
        {
            type = 0;
            body = default;
            if (Broken || _end - _start < 4) return false;
            int length = _data[_start] | _data[_start + 1] << 8 | _data[_start + 2] << 16 | _data[_start + 3] << 24;
            if (length < 1 || length > _maxFrame)
            {
                Broken = true;
                return false;
            }
            if (_end - _start < 4 + length) return false;
            type = (Msg)_data[_start + 4];
            body = new ByteReader(_data, _start + 5, length - 1);
            _start += 4 + length;
            return true;
        }
    }
}
