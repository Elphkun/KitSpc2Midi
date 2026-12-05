namespace KitSpc2Midi.Core.Emulation;

/// <summary>What the SPC700 reads, writes and waits on: the APU's RAM, ports, timers and DSP.</summary>
internal interface ISpcBus
{
    int Read(int adr);
    void Write(int adr, int val);
    void Idle();
}

/// <summary>
/// The SNES sound CPU (Sony SPC700), cycle-stepped: every bus access and idle cycle is
/// reported to the bus, which runs the timers and the DSP alongside.
/// Ported from LakeSnes by angelo_wf and contributors (MIT License,
/// https://github.com/angelo-wf/LakeSnes), snes/spc.c.
/// </summary>
internal sealed class Spc700
{
    private readonly ISpcBus _bus;
    public Spc700(ISpcBus bus) => _bus = bus;

    // registers
    public U8 a, x, y, sp;
    public U16 pc;
    // flags
    public B c, z, v, n, i, h, p, b;
    public B stopped;

    /// <summary>Set the registers from a saved state (an SPC file's header).</summary>
    public void SetState(int pc, int a, int x, int y, int psw, int sp)
    {
        this.pc = pc; this.a = a; this.x = x; this.y = y; this.sp = sp;
        setFlags(psw);
        stopped = false;
    }

    public void RunOpcode()
    {
        if (stopped) { idle(); return; }
        U8 opcode = readOpcode();
        doOpcode(opcode);
    }

    private U8 read(U16 adr) => _bus.Read(adr);
    private void write(U16 adr, U8 val) => _bus.Write(adr, val);
    private void idle() => _bus.Idle();
    private void idleWait() => _bus.Idle();

    private U8 readOpcode() {
      return read(this.pc++);
    }
    
    private U16 readOpcodeWord() {
      U8 low = readOpcode();
      return low | (readOpcode() << 8);
    }
    
    private U8 getFlags() {
      U8 val = this.n << 7;
      val |= this.v << 6;
      val |= this.p << 5;
      val |= this.b << 4;
      val |= this.h << 3;
      val |= this.i << 2;
      val |= this.z << 1;
      val |= this.c;
      return val;
    }
    
    private void setFlags(U8 val) {
      this.n = val & 0x80;
      this.v = val & 0x40;
      this.p = val & 0x20;
      this.b = val & 0x10;
      this.h = val & 8;
      this.i = val & 4;
      this.z = val & 2;
      this.c = val & 1;
    }
    
    private void setZN(U8 value) {
      this.z = value == 0;
      this.n = value & 0x80;
    }
    
    private void doBranch(U8 value, B check) {
      if(check) {
        // taken branch: 2 extra cycles
        idle();
        idle();
        this.pc += (sbyte)(int) value;
      }
    }
    
    private U8 pullByte() {
      this.sp++;
      return read(0x100 | this.sp);
    }
    
    private void pushByte(U8 value) {
      write(0x100 | this.sp, value);
      this.sp--;
    }
    
    private U16 pullWord() {
      U8 value = pullByte();
      return value | (pullByte() << 8);
    }
    
    private void pushWord(U16 value) {
      pushByte(value >> 8);
      pushByte(value & 0xff);
    }
    
    private U16 readWord(U16 adrl, U16 adrh) {
      U8 value = read(adrl);
      return value | (read(adrh) << 8);
    }
    
    private void writeWord(U16 adrl, U16 adrh, U16 value) {
      write(adrl, value & 0xff);
      write(adrh, value >> 8);
    }
    
    // adressing modes
    
    private U16 adrDp() {
      return readOpcode() | (this.p << 8);
    }
    
    private U16 adrAbs() {
      return readOpcodeWord();
    }
    
    private U16 adrInd() {
      read(this.pc);
      return this.x | (this.p << 8);
    }
    
    private U16 adrIdx() {
      U8 pointer = readOpcode();
      idle();
      return readWord(((pointer + this.x) & 0xff) | (this.p << 8), ((pointer + this.x + 1) & 0xff) | (this.p << 8));
    }
    
    private U16 adrImm() {
      return this.pc++;
    }
    
    private U16 adrDpx() {
      U16 res = ((readOpcode() + this.x) & 0xff) | (this.p << 8);
      idle();
      return res;
    }
    
    private U16 adrDpy() {
      U16 res = ((readOpcode() + this.y) & 0xff) | (this.p << 8);
      idle();
      return res;
    }
    
    private U16 adrAbx() {
      U16 res = (readOpcodeWord() + this.x) & 0xffff;
      idle();
      return res;
    }
    
    private U16 adrAby() {
      U16 res = (readOpcodeWord() + this.y) & 0xffff;
      idle();
      return res;
    }
    
    private U16 adrIdy() {
      U8 pointer = readOpcode();
      U16 adr = readWord(pointer | (this.p << 8), ((pointer + 1) & 0xff) | (this.p << 8));
      idle();
      return (adr + this.y) & 0xffff;
    }
    
    private U16 adrDpDp(ref U8 srcVal) {
      srcVal = read(readOpcode() | (this.p << 8));
      return readOpcode() | (this.p << 8);
    }
    
    private U16 adrDpImm(ref U8 srcVal) {
      srcVal = readOpcode();
      return readOpcode() | (this.p << 8);
    }
    
    private U16 adrIndInd(ref U8 srcVal) {
      read(this.pc);
      srcVal = read(this.y | (this.p << 8));
      return this.x | (this.p << 8);
    }
    
    private U8 adrAbsBit(ref U16 adr) {
      U16 adrBit = readOpcodeWord();
      adr = adrBit & 0x1fff;
      return adrBit >> 13;
    }
    
    private U16 adrDpWord(ref U16 low) {
      U8 adr = readOpcode();
      low = adr | (this.p << 8);
      return ((adr + 1) & 0xff) | (this.p << 8);
    }
    
    private U16 adrIndP() {
      read(this.pc);
      return this.x++ | (this.p << 8);
    }
    
    // opcode functions
    
    private void and(U16 adr) {
      this.a &= read(adr);
      setZN(this.a);
    }
    
    private void andm(U16 dst, U8 value) {
      U8 result = read(dst) & value;
      write(dst, result);
      setZN(result);
    }
    
    private void or(U16 adr) {
      this.a |= read(adr);
      setZN(this.a);
    }
    
    private void orm(U16 dst, U8 value) {
      U8 result = read(dst) | value;
      write(dst, result);
      setZN(result);
    }
    
    private void eor(U16 adr) {
      this.a ^= read(adr);
      setZN(this.a);
    }
    
    private void eorm(U16 dst, U8 value) {
      U8 result = read(dst) ^ value;
      write(dst, result);
      setZN(result);
    }
    
    private void adc(U16 adr) {
      U8 value = read(adr);
      int result = this.a + value + this.c;
      this.v = (this.a & 0x80) == (value & 0x80) && (value & 0x80) != (result & 0x80);
      this.h = ((this.a & 0xf) + (value & 0xf) + this.c) > 0xf;
      this.c = result > 0xff;
      this.a = result;
      setZN(this.a);
    }
    
    private void adcm(U16 dst, U8 value) {
      U8 applyOn = read(dst);
      int result = applyOn + value + this.c;
      this.v = (applyOn & 0x80) == (value & 0x80) && (value & 0x80) != (result & 0x80);
      this.h = ((applyOn & 0xf) + (value & 0xf) + this.c) > 0xf;
      this.c = result > 0xff;
      write(dst, result);
      setZN(result);
    }
    
    private void sbc(U16 adr) {
      U8 value = read(adr) ^ 0xff;
      int result = this.a + value + this.c;
      this.v = (this.a & 0x80) == (value & 0x80) && (value & 0x80) != (result & 0x80);
      this.h = ((this.a & 0xf) + (value & 0xf) + this.c) > 0xf;
      this.c = result > 0xff;
      this.a = result;
      setZN(this.a);
    }
    
    private void sbcm(U16 dst, U8 value) {
      value ^= 0xff;
      U8 applyOn = read(dst);
      int result = applyOn + value + this.c;
      this.v = (applyOn & 0x80) == (value & 0x80) && (value & 0x80) != (result & 0x80);
      this.h = ((applyOn & 0xf) + (value & 0xf) + this.c) > 0xf;
      this.c = result > 0xff;
      write(dst, result);
      setZN(result);
    }
    
    private void cmp(U16 adr) {
      U8 value = read(adr) ^ 0xff;
      int result = this.a + value + 1;
      this.c = result > 0xff;
      setZN(result);
    }
    
    private void cmpx(U16 adr) {
      U8 value = read(adr) ^ 0xff;
      int result = this.x + value + 1;
      this.c = result > 0xff;
      setZN(result);
    }
    
    private void cmpy(U16 adr) {
      U8 value = read(adr) ^ 0xff;
      int result = this.y + value + 1;
      this.c = result > 0xff;
      setZN(result);
    }
    
    private void cmpm(U16 dst, U8 value) {
      value ^= 0xff;
      int result = read(dst) + value + 1;
      this.c = result > 0xff;
      idle();
      setZN(result);
    }
    
    private void mov(U16 adr) {
      this.a = read(adr);
      setZN(this.a);
    }
    
    private void movx(U16 adr) {
      this.x = read(adr);
      setZN(this.x);
    }
    
    private void movy(U16 adr) {
      this.y = read(adr);
      setZN(this.y);
    }
    
    private void movs(U16 adr) {
      read(adr);
      write(adr, this.a);
    }
    
    private void movsx(U16 adr) {
      read(adr);
      write(adr, this.x);
    }
    
    private void movsy(U16 adr) {
      read(adr);
      write(adr, this.y);
    }
    
    private void asl(U16 adr) {
      U8 val = read(adr);
      this.c = val & 0x80;
      val <<= 1;
      write(adr, val);
      setZN(val);
    }
    
    private void lsr(U16 adr) {
      U8 val = read(adr);
      this.c = val & 1;
      val >>= 1;
      write(adr, val);
      setZN(val);
    }
    
    private void rol(U16 adr) {
      U8 val = read(adr);
      B newC = val & 0x80;
      val = (val << 1) | this.c;
      this.c = newC;
      write(adr, val);
      setZN(val);
    }
    
    private void ror(U16 adr) {
      U8 val = read(adr);
      B newC = val & 1;
      val = (val >> 1) | (this.c << 7);
      this.c = newC;
      write(adr, val);
      setZN(val);
    }
    
    private void inc(U16 adr) {
      U8 val = read(adr) + 1;
      write(adr, val);
      setZN(val);
    }
    
    private void dec(U16 adr) {
      U8 val = read(adr) - 1;
      write(adr, val);
      setZN(val);
    }
    
    private void doOpcode(U8 opcode) {
      switch(opcode) {
        case 0x00: { // nop imp
          read(this.pc);
          // no operation
          break;
        }
        case 0x01:
        case 0x11:
        case 0x21:
        case 0x31:
        case 0x41:
        case 0x51:
        case 0x61:
        case 0x71:
        case 0x81:
        case 0x91:
        case 0xa1:
        case 0xb1:
        case 0xc1:
        case 0xd1:
        case 0xe1:
        case 0xf1: { // tcall imp
          read(this.pc);
          idle();
          pushWord(this.pc);
          idle();
          U16 adr = 0xffde - (2 * (opcode >> 4));
          this.pc = readWord(adr, adr + 1);
          break;
        }
        case 0x02:
        case 0x22:
        case 0x42:
        case 0x62:
        case 0x82:
        case 0xa2:
        case 0xc2:
        case 0xe2: { // set1 dp
          U16 adr = adrDp();
          write(adr, read(adr) | (1 << (opcode >> 5)));
          break;
        }
        case 0x12:
        case 0x32:
        case 0x52:
        case 0x72:
        case 0x92:
        case 0xb2:
        case 0xd2:
        case 0xf2: { // clr1 dp
          U16 adr = adrDp();
          write(adr, read(adr) & ~(1 << (opcode >> 5)));
          break;
        }
        case 0x03:
        case 0x23:
        case 0x43:
        case 0x63:
        case 0x83:
        case 0xa3:
        case 0xc3:
        case 0xe3: { // bbs dp, rel
          U8 val = read(adrDp());
          idle();
          doBranch(readOpcode(), val & (1 << (opcode >> 5)));
          break;
        }
        case 0x13:
        case 0x33:
        case 0x53:
        case 0x73:
        case 0x93:
        case 0xb3:
        case 0xd3:
        case 0xf3: { // bbc dp, rel
          U8 val = read(adrDp());
          idle();
          doBranch(readOpcode(), (val & (1 << (opcode >> 5))) == 0);
          break;
        }
        case 0x04: { // or  dp
          or(adrDp());
          break;
        }
        case 0x05: { // or  abs
          or(adrAbs());
          break;
        }
        case 0x06: { // or  ind
          or(adrInd());
          break;
        }
        case 0x07: { // or  idx
          or(adrIdx());
          break;
        }
        case 0x08: { // or  imm
          or(adrImm());
          break;
        }
        case 0x09: { // orm dp, dp
          U8 src = 0;
          U16 dst = adrDpDp(ref src);
          orm(dst, src);
          break;
        }
        case 0x0a: { // or1 abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          this.c = this.c | ((read(adr) >> bit) & 1);
          idle();
          break;
        }
        case 0x0b: { // asl dp
          asl(adrDp());
          break;
        }
        case 0x0c: { // asl abs
          asl(adrAbs());
          break;
        }
        case 0x0d: { // pushp imp
          read(this.pc);
          pushByte(getFlags());
          idle();
          break;
        }
        case 0x0e: { // tset1 abs
          U16 adr = adrAbs();
          U8 val = read(adr);
          read(adr);
          U8 result = this.a + (val ^ 0xff) + 1;
          setZN(result);
          write(adr, val | this.a);
          break;
        }
        case 0x0f: { // brk imp
          read(this.pc);
          pushWord(this.pc);
          pushByte(getFlags());
          idle();
          this.i = false;
          this.b = true;
          this.pc = readWord(0xffde, 0xffdf);
          break;
        }
        case 0x10: { // bpl rel
          doBranch(readOpcode(), !this.n);
          break;
        }
        case 0x14: { // or  dpx
          or(adrDpx());
          break;
        }
        case 0x15: { // or  abx
          or(adrAbx());
          break;
        }
        case 0x16: { // or  aby
          or(adrAby());
          break;
        }
        case 0x17: { // or  idy
          or(adrIdy());
          break;
        }
        case 0x18: { // orm dp, imm
          U8 src = 0;
          U16 dst = adrDpImm(ref src);
          orm(dst, src);
          break;
        }
        case 0x19: { // orm ind, ind
          U8 src = 0;
          U16 dst = adrIndInd(ref src);
          orm(dst, src);
          break;
        }
        case 0x1a: { // decw dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          U16 value = read(low) - 1;
          write(low, value & 0xff);
          value += read(high) << 8;
          write(high, value >> 8);
          this.z = value == 0;
          this.n = value & 0x8000;
          break;
        }
        case 0x1b: { // asl dpx
          asl(adrDpx());
          break;
        }
        case 0x1c: { // asla imp
          read(this.pc);
          this.c = this.a & 0x80;
          this.a <<= 1;
          setZN(this.a);
          break;
        }
        case 0x1d: { // decx imp
          read(this.pc);
          this.x--;
          setZN(this.x);
          break;
        }
        case 0x1e: { // cmpx abs
          cmpx(adrAbs());
          break;
        }
        case 0x1f: { // jmp iax
          U16 pointer = readOpcodeWord();
          idle();
          this.pc = readWord((pointer + this.x) & 0xffff, (pointer + this.x + 1) & 0xffff);
          break;
        }
        case 0x20: { // clrp imp
          read(this.pc);
          this.p = false;
          break;
        }
        case 0x24: { // and dp
          and(adrDp());
          break;
        }
        case 0x25: { // and abs
          and(adrAbs());
          break;
        }
        case 0x26: { // and ind
          and(adrInd());
          break;
        }
        case 0x27: { // and idx
          and(adrIdx());
          break;
        }
        case 0x28: { // and imm
          and(adrImm());
          break;
        }
        case 0x29: { // andm dp, dp
          U8 src = 0;
          U16 dst = adrDpDp(ref src);
          andm(dst, src);
          break;
        }
        case 0x2a: { // or1n abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          this.c = this.c | (~(read(adr) >> bit) & 1);
          idle();
          break;
        }
        case 0x2b: { // rol dp
          rol(adrDp());
          break;
        }
        case 0x2c: { // rol abs
          rol(adrAbs());
          break;
        }
        case 0x2d: { // pusha imp
          read(this.pc);
          pushByte(this.a);
          idle();
          break;
        }
        case 0x2e: { // cbne dp, rel
          U8 val = read(adrDp()) ^ 0xff;
          idle();
          U8 result = this.a + val + 1;
          doBranch(readOpcode(), result != 0);
          break;
        }
        case 0x2f: { // bra rel
          doBranch(readOpcode(), true);
          break;
        }
        case 0x30: { // bmi rel
          doBranch(readOpcode(), this.n);
          break;
        }
        case 0x34: { // and dpx
          and(adrDpx());
          break;
        }
        case 0x35: { // and abx
          and(adrAbx());
          break;
        }
        case 0x36: { // and aby
          and(adrAby());
          break;
        }
        case 0x37: { // and idy
          and(adrIdy());
          break;
        }
        case 0x38: { // andm dp, imm
          U8 src = 0;
          U16 dst = adrDpImm(ref src);
          andm(dst, src);
          break;
        }
        case 0x39: { // andm ind, ind
          U8 src = 0;
          U16 dst = adrIndInd(ref src);
          andm(dst, src);
          break;
        }
        case 0x3a: { // incw dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          U16 value = read(low) + 1;
          write(low, value & 0xff);
          value += read(high) << 8;
          write(high, value >> 8);
          this.z = value == 0;
          this.n = value & 0x8000;
          break;
        }
        case 0x3b: { // rol dpx
          rol(adrDpx());
          break;
        }
        case 0x3c: { // rola imp
          read(this.pc);
          B newC = this.a & 0x80;
          this.a = (this.a << 1) | this.c;
          this.c = newC;
          setZN(this.a);
          break;
        }
        case 0x3d: { // incx imp
          read(this.pc);
          this.x++;
          setZN(this.x);
          break;
        }
        case 0x3e: { // cmpx dp
          cmpx(adrDp());
          break;
        }
        case 0x3f: { // call abs
          U16 dst = readOpcodeWord();
          idle();
          pushWord(this.pc);
          idle();
          idle();
          this.pc = dst;
          break;
        }
        case 0x40: { // setp imp
          read(this.pc);
          this.p = true;
          break;
        }
        case 0x44: { // eor dp
          eor(adrDp());
          break;
        }
        case 0x45: { // eor abs
          eor(adrAbs());
          break;
        }
        case 0x46: { // eor ind
          eor(adrInd());
          break;
        }
        case 0x47: { // eor idx
          eor(adrIdx());
          break;
        }
        case 0x48: { // eor imm
          eor(adrImm());
          break;
        }
        case 0x49: { // eorm dp, dp
          U8 src = 0;
          U16 dst = adrDpDp(ref src);
          eorm(dst, src);
          break;
        }
        case 0x4a: { // and1 abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          this.c = this.c & ((read(adr) >> bit) & 1);
          break;
        }
        case 0x4b: { // lsr dp
          lsr(adrDp());
          break;
        }
        case 0x4c: { // lsr abs
          lsr(adrAbs());
          break;
        }
        case 0x4d: { // pushx imp
          read(this.pc);
          pushByte(this.x);
          idle();
          break;
        }
        case 0x4e: { // tclr1 abs
          U16 adr = adrAbs();
          U8 val = read(adr);
          read(adr);
          U8 result = this.a + (val ^ 0xff) + 1;
          setZN(result);
          write(adr, val & ~this.a);
          break;
        }
        case 0x4f: { // pcall dp
          U8 dst = readOpcode();
          idle();
          pushWord(this.pc);
          idle();
          this.pc = 0xff00 | dst;
          break;
        }
        case 0x50: { // bvc rel
          doBranch(readOpcode(), !this.v);
          break;
        }
        case 0x54: { // eor dpx
          eor(adrDpx());
          break;
        }
        case 0x55: { // eor abx
          eor(adrAbx());
          break;
        }
        case 0x56: { // eor aby
          eor(adrAby());
          break;
        }
        case 0x57: { // eor idy
          eor(adrIdy());
          break;
        }
        case 0x58: { // eorm dp, imm
          U8 src = 0;
          U16 dst = adrDpImm(ref src);
          eorm(dst, src);
          break;
        }
        case 0x59: { // eorm ind, ind
          U8 src = 0;
          U16 dst = adrIndInd(ref src);
          eorm(dst, src);
          break;
        }
        case 0x5a: { // cmpw dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          U16 value = readWord(low, high) ^ 0xffff;
          U16 ya = this.a | (this.y << 8);
          int result = ya + value + 1;
          this.c = result > 0xffff;
          this.z = (result & 0xffff) == 0;
          this.n = result & 0x8000;
          break;
        }
        case 0x5b: { // lsr dpx
          lsr(adrDpx());
          break;
        }
        case 0x5c: { // lsra imp
          read(this.pc);
          this.c = this.a & 1;
          this.a >>= 1;
          setZN(this.a);
          break;
        }
        case 0x5d: { // movxa imp
          read(this.pc);
          this.x = this.a;
          setZN(this.x);
          break;
        }
        case 0x5e: { // cmpy abs
          cmpy(adrAbs());
          break;
        }
        case 0x5f: { // jmp abs
          this.pc = readOpcodeWord();
          break;
        }
        case 0x60: { // clrc imp
          read(this.pc);
          this.c = false;
          break;
        }
        case 0x64: { // cmp dp
          cmp(adrDp());
          break;
        }
        case 0x65: { // cmp abs
          cmp(adrAbs());
          break;
        }
        case 0x66: { // cmp ind
          cmp(adrInd());
          break;
        }
        case 0x67: { // cmp idx
          cmp(adrIdx());
          break;
        }
        case 0x68: { // cmp imm
          cmp(adrImm());
          break;
        }
        case 0x69: { // cmpm dp, dp
          U8 src = 0;
          U16 dst = adrDpDp(ref src);
          cmpm(dst, src);
          break;
        }
        case 0x6a: { // and1n abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          this.c = this.c & (~(read(adr) >> bit) & 1);
          break;
        }
        case 0x6b: { // ror dp
          ror(adrDp());
          break;
        }
        case 0x6c: { // ror abs
          ror(adrAbs());
          break;
        }
        case 0x6d: { // pushy imp
          read(this.pc);
          pushByte(this.y);
          idle();
          break;
        }
        case 0x6e: { // dbnz dp, rel
          U16 adr = adrDp();
          U8 result = read(adr) - 1;
          write(adr, result);
          doBranch(readOpcode(), result != 0);
          break;
        }
        case 0x6f: { // ret imp
          read(this.pc);
          idle();
          this.pc = pullWord();
          break;
        }
        case 0x70: { // bvs rel
          doBranch(readOpcode(), this.v);
          break;
        }
        case 0x74: { // cmp dpx
          cmp(adrDpx());
          break;
        }
        case 0x75: { // cmp abx
          cmp(adrAbx());
          break;
        }
        case 0x76: { // cmp aby
          cmp(adrAby());
          break;
        }
        case 0x77: { // cmp idy
          cmp(adrIdy());
          break;
        }
        case 0x78: { // cmpm dp, imm
          U8 src = 0;
          U16 dst = adrDpImm(ref src);
          cmpm(dst, src);
          break;
        }
        case 0x79: { // cmpm ind, ind
          U8 src = 0;
          U16 dst = adrIndInd(ref src);
          cmpm(dst, src);
          break;
        }
        case 0x7a: { // addw dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          U8 vall = read(low);
          idle();
          U16 value = vall | (read(high) << 8);
          U16 ya = this.a | (this.y << 8);
          int result = ya + value;
          this.v = (ya & 0x8000) == (value & 0x8000) && (value & 0x8000) != (result & 0x8000);
          this.h = ((ya & 0xfff) + (value & 0xfff)) > 0xfff;
          this.c = result > 0xffff;
          this.z = (result & 0xffff) == 0;
          this.n = result & 0x8000;
          this.a = result & 0xff;
          this.y = result >> 8;
          break;
        }
        case 0x7b: { // ror dpx
          ror(adrDpx());
          break;
        }
        case 0x7c: { // rora imp
          read(this.pc);
          B newC = this.a & 1;
          this.a = (this.a >> 1) | (this.c << 7);
          this.c = newC;
          setZN(this.a);
          break;
        }
        case 0x7d: { // movax imp
          read(this.pc);
          this.a = this.x;
          setZN(this.a);
          break;
        }
        case 0x7e: { // cmpy dp
          cmpy(adrDp());
          break;
        }
        case 0x7f: { // reti imp
          read(this.pc);
          idle();
          setFlags(pullByte());
          this.pc = pullWord();
          break;
        }
        case 0x80: { // setc imp
          read(this.pc);
          this.c = true;
          break;
        }
        case 0x84: { // adc dp
          adc(adrDp());
          break;
        }
        case 0x85: { // adc abs
          adc(adrAbs());
          break;
        }
        case 0x86: { // adc ind
          adc(adrInd());
          break;
        }
        case 0x87: { // adc idx
          adc(adrIdx());
          break;
        }
        case 0x88: { // adc imm
          adc(adrImm());
          break;
        }
        case 0x89: { // adcm dp, dp
          U8 src = 0;
          U16 dst = adrDpDp(ref src);
          adcm(dst, src);
          break;
        }
        case 0x8a: { // eor1 abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          this.c = this.c ^ ((read(adr) >> bit) & 1);
          idle();
          break;
        }
        case 0x8b: { // dec dp
          dec(adrDp());
          break;
        }
        case 0x8c: { // dec abs
          dec(adrAbs());
          break;
        }
        case 0x8d: { // movy imm
          movy(adrImm());
          break;
        }
        case 0x8e: { // popp imp
          read(this.pc);
          idle();
          setFlags(pullByte());
          break;
        }
        case 0x8f: { // movm dp, imm
          U8 val = 0;
          U16 dst = adrDpImm(ref val);
          read(dst);
          write(dst, val);
          break;
        }
        case 0x90: { // bcc rel
          doBranch(readOpcode(), !this.c);
          break;
        }
        case 0x94: { // adc dpx
          adc(adrDpx());
          break;
        }
        case 0x95: { // adc abx
          adc(adrAbx());
          break;
        }
        case 0x96: { // adc aby
          adc(adrAby());
          break;
        }
        case 0x97: { // adc idy
          adc(adrIdy());
          break;
        }
        case 0x98: { // adcm dp, imm
          U8 src = 0;
          U16 dst = adrDpImm(ref src);
          adcm(dst, src);
          break;
        }
        case 0x99: { // adcm ind, ind
          U8 src = 0;
          U16 dst = adrIndInd(ref src);
          adcm(dst, src);
          break;
        }
        case 0x9a: { // subw dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          U8 vall = read(low);
          idle();
          U16 value = (vall | (read(high) << 8)) ^ 0xffff;
          U16 ya = this.a | (this.y << 8);
          int result = ya + value + 1;
          this.v = (ya & 0x8000) == (value & 0x8000) && (value & 0x8000) != (result & 0x8000);
          this.h = ((ya & 0xfff) + (value & 0xfff) + 1) > 0xfff;
          this.c = result > 0xffff;
          this.z = (result & 0xffff) == 0;
          this.n = result & 0x8000;
          this.a = result & 0xff;
          this.y = result >> 8;
          break;
        }
        case 0x9b: { // dec dpx
          dec(adrDpx());
          break;
        }
        case 0x9c: { // deca imp
          read(this.pc);
          this.a--;
          setZN(this.a);
          break;
        }
        case 0x9d: { // movxp imp
          read(this.pc);
          this.x = this.sp;
          setZN(this.x);
          break;
        }
        case 0x9e: { // div imp
          read(this.pc);
          for(int i = 0; i < 10; i++) idle();
          this.h = (this.x & 0xf) <= (this.y & 0xf);
          int yva = (this.y << 8) | this.a;
          int x = this.x << 9;
          for(int i = 0; i < 9; i++) {
            yva <<= 1;
            yva |= (yva & 0x20000) != 0 ? 1 : 0;
            yva &= 0x1ffff;
            if(yva >= x) yva ^= 1;
            if((yva & 1) != 0) yva -= x;
            yva &= 0x1ffff;
          }
          this.y = yva >> 9;
          this.v = yva & 0x100;
          this.a = yva & 0xff;
          setZN(this.a);
          break;
        }
        case 0x9f: { // xcn imp
          read(this.pc);
          idle();
          idle();
          idle();
          this.a = (this.a >> 4) | (this.a << 4);
          setZN(this.a);
          break;
        }
        case 0xa0: { // ei  imp
          read(this.pc);
          idle();
          this.i = true;
          break;
        }
        case 0xa4: { // sbc dp
          sbc(adrDp());
          break;
        }
        case 0xa5: { // sbc abs
          sbc(adrAbs());
          break;
        }
        case 0xa6: { // sbc ind
          sbc(adrInd());
          break;
        }
        case 0xa7: { // sbc idx
          sbc(adrIdx());
          break;
        }
        case 0xa8: { // sbc imm
          sbc(adrImm());
          break;
        }
        case 0xa9: { // sbcm dp, dp
          U8 src = 0;
          U16 dst = adrDpDp(ref src);
          sbcm(dst, src);
          break;
        }
        case 0xaa: { // mov1 abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          this.c = (read(adr) >> bit) & 1;
          break;
        }
        case 0xab: { // inc dp
          inc(adrDp());
          break;
        }
        case 0xac: { // inc abs
          inc(adrAbs());
          break;
        }
        case 0xad: { // cmpy imm
          cmpy(adrImm());
          break;
        }
        case 0xae: { // popa imp
          read(this.pc);
          idle();
          this.a = pullByte();
          break;
        }
        case 0xaf: { // movs ind+
          U16 adr = adrIndP();
          idle();
          write(adr, this.a);
          break;
        }
        case 0xb0: { // bcs rel
          doBranch(readOpcode(), this.c);
          break;
        }
        case 0xb4: { // sbc dpx
          sbc(adrDpx());
          break;
        }
        case 0xb5: { // sbc abx
          sbc(adrAbx());
          break;
        }
        case 0xb6: { // sbc aby
          sbc(adrAby());
          break;
        }
        case 0xb7: { // sbc idy
          sbc(adrIdy());
          break;
        }
        case 0xb8: { // sbcm dp, imm
          U8 src = 0;
          U16 dst = adrDpImm(ref src);
          sbcm(dst, src);
          break;
        }
        case 0xb9: { // sbcm ind, ind
          U8 src = 0;
          U16 dst = adrIndInd(ref src);
          sbcm(dst, src);
          break;
        }
        case 0xba: { // movw dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          U8 vall = read(low);
          idle();
          U16 val = vall | (read(high) << 8);
          this.a = val & 0xff;
          this.y = val >> 8;
          this.z = val == 0;
          this.n = val & 0x8000;
          break;
        }
        case 0xbb: { // inc dpx
          inc(adrDpx());
          break;
        }
        case 0xbc: { // inca imp
          read(this.pc);
          this.a++;
          setZN(this.a);
          break;
        }
        case 0xbd: { // movpx imp
          read(this.pc);
          this.sp = this.x;
          break;
        }
        case 0xbe: { // das imp
          read(this.pc);
          idle();
          if(this.a > 0x99 || !this.c) {
            this.a -= 0x60;
            this.c = false;
          }
          if((this.a & 0xf) > 9 || !this.h) {
            this.a -= 6;
          }
          setZN(this.a);
          break;
        }
        case 0xbf: { // mov ind+
          U16 adr = adrIndP();
          this.a = read(adr);
          idle();
          setZN(this.a);
          break;
        }
        case 0xc0: { // di  imp
          read(this.pc);
          idle();
          this.i = false;
          break;
        }
        case 0xc4: { // movs dp
          movs(adrDp());
          break;
        }
        case 0xc5: { // movs abs
          movs(adrAbs());
          break;
        }
        case 0xc6: { // movs ind
          movs(adrInd());
          break;
        }
        case 0xc7: { // movs idx
          movs(adrIdx());
          break;
        }
        case 0xc8: { // cmpx imm
          cmpx(adrImm());
          break;
        }
        case 0xc9: { // movsx abs
          movsx(adrAbs());
          break;
        }
        case 0xca: { // mov1s abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          U8 result = (read(adr) & (~(1 << bit))) | (this.c << bit);
          idle();
          write(adr, result);
          break;
        }
        case 0xcb: { // movsy dp
          movsy(adrDp());
          break;
        }
        case 0xcc: { // movsy abs
          movsy(adrAbs());
          break;
        }
        case 0xcd: { // movx imm
          movx(adrImm());
          break;
        }
        case 0xce: { // popx imp
          read(this.pc);
          idle();
          this.x = pullByte();
          break;
        }
        case 0xcf: { // mul imp
          read(this.pc);
          for(int i = 0; i < 7; i++) idle();
          U16 result = this.a * this.y;
          this.a = result & 0xff;
          this.y = result >> 8;
          setZN(this.y);
          break;
        }
        case 0xd0: { // bne rel
          doBranch(readOpcode(), !this.z);
          break;
        }
        case 0xd4: { // movs dpx
          movs(adrDpx());
          break;
        }
        case 0xd5: { // movs abx
          movs(adrAbx());
          break;
        }
        case 0xd6: { // movs aby
          movs(adrAby());
          break;
        }
        case 0xd7: { // movs idy
          movs(adrIdy());
          break;
        }
        case 0xd8: { // movsx dp
          movsx(adrDp());
          break;
        }
        case 0xd9: { // movsx dpy
          movsx(adrDpy());
          break;
        }
        case 0xda: { // movws dp
          U16 low = 0;
          U16 high = adrDpWord(ref low);
          read(low);
          write(low, this.a);
          write(high, this.y);
          break;
        }
        case 0xdb: { // movsy dpx
          movsy(adrDpx());
          break;
        }
        case 0xdc: { // decy imp
          read(this.pc);
          this.y--;
          setZN(this.y);
          break;
        }
        case 0xdd: { // movay imp
          read(this.pc);
          this.a = this.y;
          setZN(this.a);
          break;
        }
        case 0xde: { // cbne dpx, rel
          U8 val = read(adrDpx()) ^ 0xff;
          idle();
          U8 result = this.a + val + 1;
          doBranch(readOpcode(), result != 0);
          break;
        }
        case 0xdf: { // daa imp
          read(this.pc);
          idle();
          if(this.a > 0x99 || this.c) {
            this.a += 0x60;
            this.c = true;
          }
          if((this.a & 0xf) > 9 || this.h) {
            this.a += 6;
          }
          setZN(this.a);
          break;
        }
        case 0xe0: { // clrv imp
          read(this.pc);
          this.v = false;
          this.h = false;
          break;
        }
        case 0xe4: { // mov dp
          mov(adrDp());
          break;
        }
        case 0xe5: { // mov abs
          mov(adrAbs());
          break;
        }
        case 0xe6: { // mov ind
          mov(adrInd());
          break;
        }
        case 0xe7: { // mov idx
          mov(adrIdx());
          break;
        }
        case 0xe8: { // mov imm
          mov(adrImm());
          break;
        }
        case 0xe9: { // movx abs
          movx(adrAbs());
          break;
        }
        case 0xea: { // not1 abs.bit
          U16 adr = 0;
          U8 bit = adrAbsBit(ref adr);
          U8 result = read(adr) ^ (1 << bit);
          write(adr, result);
          break;
        }
        case 0xeb: { // movy dp
          movy(adrDp());
          break;
        }
        case 0xec: { // movy abs
          movy(adrAbs());
          break;
        }
        case 0xed: { // notc imp
          read(this.pc);
          idle();
          this.c = !this.c;
          break;
        }
        case 0xee: { // popy imp
          read(this.pc);
          idle();
          this.y = pullByte();
          break;
        }
        case 0xef: { // sleep imp
          read(this.pc);
          idle();
          this.stopped = true; // no interrupts, so sleeping stops as well
          break;
        }
        case 0xf0: { // beq rel
          doBranch(readOpcode(), this.z);
          break;
        }
        case 0xf4: { // mov dpx
          mov(adrDpx());
          break;
        }
        case 0xf5: { // mov abx
          mov(adrAbx());
          break;
        }
        case 0xf6: { // mov aby
          mov(adrAby());
          break;
        }
        case 0xf7: { // mov idy
          mov(adrIdy());
          break;
        }
        case 0xf8: { // movx dp
          movx(adrDp());
          break;
        }
        case 0xf9: { // movx dpy
          movx(adrDpy());
          break;
        }
        case 0xfa: { // movm dp, dp
          U8 val = 0;
          U16 dst = adrDpDp(ref val);
          write(dst, val);
          break;
        }
        case 0xfb: { // movy dpx
          movy(adrDpx());
          break;
        }
        case 0xfc: { // incy imp
          read(this.pc);
          this.y++;
          setZN(this.y);
          break;
        }
        case 0xfd: { // movya imp
          read(this.pc);
          this.y = this.a;
          setZN(this.y);
          break;
        }
        case 0xfe: { // dbnzy rel
          read(this.pc);
          idle();
          this.y--;
          doBranch(readOpcode(), this.y != 0);
          break;
        }
        case 0xff: { // stop imp
          read(this.pc);
          idle();
          this.stopped = true;
          break;
        }
      }
    }
}
