package luminpack

import (
	"encoding/binary"
	"errors"
	"math"
	"sort"
)

var errLum3 = errors.New("invalid LUM3 compression frame")

func bad3() { panic(errLum3) }

func compressLum3(input []byte) ([]byte, error) {
	if len(input) > 2147483638 {
		return nil, errLum3
	}
	frame := make([]byte, len(input)+9)
	return frame[:writeFrame3(input, frame)], nil
}

func decompressFrame(frame []byte, expected int) (result []byte, err error) {
	if len(frame) < 4 || le32(frame, 0) != 0x334d554c {
		return decompressLum2(frame, expected)
	}
	defer func() {
		if v := recover(); v != nil {
			if v != errLum3 {
				panic(v)
			}
			result, err = nil, errLum3
		}
	}()
	n := checkHeader3(frame)
	if n != expected {
		bad3()
	}
	if n > 0 && (n-1)/255 >= len(frame)-9 {
		if n > 64*1024*1024 {
			bad3()
		}
		readFrame3(frame, nil, n)
	}
	result = make([]byte, n)
	readFrame3(frame, result, n)
	return result, nil
}

func get8(a []byte, i int) int                  { return int(a[i]) }
func put8(a []byte, i, v int)                   { a[i] = byte(v) }
func le32(a []byte, i int) int                  { return int(int32(binary.LittleEndian.Uint32(a[i:]))) }
func put32(a []byte, i, v int)                  { binary.LittleEndian.PutUint32(a[i:], uint32(v)) }
func copy3(s []byte, i int, t []byte, j, n int) { copy(t[j:j+n], s[i:i+n]) }
func add32(a, b int) int                        { return int(int32(a) + int32(b)) }
func sub32(a, b int) int                        { return int(int32(a) - int32(b)) }
func shr(a, b int) int                          { return int(uint32(a) >> b) }
func hash3(s []byte, i, bits, shift int) int {
	return int((binary.LittleEndian.Uint64(s[i:]) * (uint64(889523592379) << shift)) >> (64 - bits))
}
func sort3(a []int, n int) { sort.Ints(a[:n]) }
func logScore(n int) float64 {
	if n == 0 {
		return 0
	}
	return float64(n) * math.Log2(float64(n))
}
func div3(a int, b int) int {
	return a / b
}

func le16(s []byte, p int) int {
	return get8(s, p) + 256*get8(s, p+1)
}

func checkHeader3(s []byte) int {
	if len(s) < 9 || le32(s, 0) != 0x334d554c {
		bad3()
	}
	n := le32(s, 4)
	mode := get8(s, 8)
	size := len(s) - 9
	if n < 0 || n > 2147483638 || mode == 10 || mode > 11 {
		bad3()
	}
	if mode == 0 {
		if size != n {
			bad3()
		}
	} else if size == 0 || size >= n || n < 32 || (mode != 1 && n < 64) {
		bad3()
	}
	return n
}

// Each escape is canonical. A four-byte extension stores the entire extra length.
func extra3(s []byte, p int, end int, bias int) int {
	if p >= end {
		bad3()
	}
	v := get8(s, p)
	if v == 255 {
		if end-p < 5 {
			bad3()
		}
		v = le32(s, p+1)
		if v < 255 || v > 2147483647-bias {
			bad3()
		}
	}
	return v
}

// Reuse the prefix just produced to double the available history.
func repeat3(dst []byte, p int, dist int, n int) {
	first := p - dist
	for n > 0 {
		width := min(n, p-first)
		copy3(dst, first, dst, p, width)
		n -= width
		p += width
	}
}

// Commands grow backwards. The literal cursor must finish with five or more bytes.
func commands3(s []byte, p int, end int, count int, step int, dst []byte, base int, n int) {
	if count <= 0 || count > end-p-5 || count%step != 0 {
		bad3()
	}
	stop := end - count
	t := 0
	expand := len(dst) != 0
	for end > stop {
		end -= step
		dist := le16(s, end) + 1
		lit := 0
		run := 0
		litMax := 255
		runMax := 259
		if step == 4 {
			lit = get8(s, end+2)
			run = get8(s, end+3) + 4
		} else if step == 3 {
			tag := get8(s, end)
			dist = le16(s, end+1)
			lit = tag & 15
			run = (tag >> 4) + 4
			litMax = 15
			runMax = 19
		} else {
			tag := get8(s, end+1)
			dist = get8(s, end) + 1
			if tag >= 128 {
				if p >= stop || get8(s, p) == 0 {
					bad3()
				}
				dist += 256 * get8(s, p)
				p++
			}
			lit = tag & 7
			run = ((tag >> 3) & 15) + 6
			litMax = 7
			runMax = 21
		}
		if lit == litMax {
			extra := extra3(s, p, stop, lit)
			lit += extra
			p++
			if extra >= 255 {
				p += 4
			}
		}
		if run == runMax {
			extra := extra3(s, p, stop, run)
			run += extra
			p++
			if extra >= 255 {
				p += 4
			}
		}
		if lit > stop-p || lit > n-t || run > n-t-lit || dist == 0 || dist > t+lit {
			bad3()
		}
		if expand {
			copy3(s, p, dst, base+t, lit)
			repeat3(dst, base+t+lit, dist, run)
		}
		t += lit + run
		p += lit
	}
	if stop-p < 5 || stop-p != n-t {
		bad3()
	}
	if expand {
		copy3(s, p, dst, base+t, n-t)
	}
}

func reverse3(value int, width int) int {
	result := 0
	for i := 0; i < width; i++ {
		result = result*2 + (value & 1)
		value = value >> 1
	}
	return result
}

// Only a complete prefix tree may be used as an eleven-bit lookup table.
func prefix3(s []byte, start int, end int, dst []byte, base int, n int) {
	if n < 1024 || end-start < 196 {
		bad3()
	}
	codes := make([]int, 12)
	table := make([]int, 2048)
	for i := 0; i < 256; i++ {
		width := (get8(s, start+(i>>1)) >> (4 * (i & 1))) & 15
		if width > 11 {
			bad3()
		}
		codes[width]++
	}
	next := 0
	for i := 1; i <= 11; i++ {
		count := codes[i]
		codes[i] = next
		next = 2 * (next + count)
	}
	if next != 4096 {
		bad3()
	}
	for i := 0; i < 256; i++ {
		width := (get8(s, start+(i>>1)) >> (4 * (i & 1))) & 15
		if width != 0 {
			code := reverse3(codes[width], width)
			codes[width]++
			for j := code; j < 2048; j += 1 << width {
				table[j] = (i << 4) + width
			}
		}
	}
	end -= 7
	for j := 0; j < 7; j++ {
		if get8(s, end+j) != 0 {
			bad3()
		}
	}
	lane := div3(n, 13)
	p := start + 176
	for k := 0; k < 13; k++ {
		size := end - p
		count := n - k*lane
		if k < 12 {
			size = le32(s, start+128+4*k)
			count = lane
		}
		if size <= 0 || size > end-p {
			bad3()
		}
		bit := 0
		for i := 0; i < count; i++ {
			if bit >= size*8 {
				bad3()
			}
			entry := table[shr(le32(s, p+(bit>>3)), bit&7)&2047]
			put8(dst, base+k*lane+i, entry>>4)
			bit += entry & 15
		}
		if ((bit+7)>>3) != size || bit > size*8 || ((bit&7) != 0 && (get8(s, p+(bit>>3))>>(bit&7)) != 0) {
			bad3()
		}
		p += size
	}
}

// Negative stream lengths select the packed length planes, never the offsets.
func stream3(s []byte, p int, dst []byte, base int, n int, lengths bool) int {
	if len(s)-p < 4 {
		bad3()
	}
	size := le32(s, p)
	p += 4
	if size == 0 {
		if n > len(s)-p {
			bad3()
		}
		copy3(s, p, dst, base, n)
		return p + n
	}
	if size > 0 {
		if size >= n || size > len(s)-p {
			bad3()
		}
		prefix3(s, p, p+size, dst, base, n)
		return p + size
	}
	count := n - n%16
	if !lengths || n < 128 || size <= -n || size < -(len(s)-p) || -size < (count>>1)+n-count+8 {
		bad3()
	}
	end := p - size
	stop := end - 8 - (n - count)
	q := p + (count >> 1)
	for i := 0; i < count; i++ {
		a := get8(s, p+(i>>4)*8+(i&7))
		v := (a >> ((i & 8) >> 1)) & 15
		if v == 15 {
			if q >= stop || get8(s, q) < 15 {
				bad3()
			}
			v = get8(s, q)
			q++
		}
		put8(dst, base+i, v)
	}
	if q != stop || le32(s, end-8) != 0 || le32(s, end-4) != 0 {
		bad3()
	}
	copy3(s, q, dst, base+count, n-count)
	return end
}

// Scratch space is capped at two one-MiB buffers even during a size-only check.
func blocks3(s []byte, dst []byte, n int) {
	if n < 16384 {
		bad3()
	}
	size := min(n, 1048576)
	tmp := make([]byte, size)
	planes := make([]byte, size)
	p := 9
	base := 0
	for base < n {
		size = min(1048576, n-base)
		if len(s)-p < 8 {
			bad3()
		}
		flags := le32(s, p)
		data := flags & 2147483647
		count := le32(s, p+4)
		p += 8
		if data > size || count < 0 || count > size || count%4 != 0 {
			bad3()
		}
		if count == 0 {
			if data != size {
				bad3()
			}
		} else if size < 32 || data < 5 || data+count+4 >= size {
			bad3()
		}
		if flags < 0 {
			if data < 16384 {
				bad3()
			}
			mid := (data + 1) >> 1
			p = stream3(s, p, planes, 0, mid, false)
			p = stream3(s, p, planes, mid, data-mid, false)
			for j := 0; j < 2; j++ {
				v := 0
				for i := j; i < data; i += 2 {
					v += get8(planes, mid*j+(i>>1))
					put8(tmp, i, v)
				}
			}
		} else {
			p = stream3(s, p, tmp, 0, data, false)
		}
		if count == 0 {
			if len(dst) != 0 {
				copy3(tmp, 0, dst, base, size)
			}
		} else {
			width := count >> 2
			for j := 0; j < 4; j++ {
				p = stream3(s, p, planes, 0, width, j >= 2)
				for i := 0; i < width; i++ {
					put8(tmp, data+4*i+j, get8(planes, i))
				}
			}
			commands3(tmp, 0, data+count, count, 4, dst, base, size)
		}
		base += size
	}
	if p != len(s) {
		bad3()
	}
}

// A full column packet has 32 rows of 16 words. Partial packets have four lanes.
func columnSize3(n int, width int) int {
	groups := n >> 4
	return 5 + (groups>>5)*width*16 + ((((groups&31)*width + 31) >> 5) * 16) + (n & 15)
}

func columns3(src []byte, p int, dst []byte, q int, n int, width int, origin int, encode bool) {
	for n >= 16 {
		step := 16
		rows := n >> 4
		if n >= 2048 {
			step = 64
			rows = 32
		}
		words := (rows*width + 31) >> 5
		for j := 0; j < step; j += 4 {
			bit := 0
			slot := j
			acc := 0
			for k := 0; k < rows; k++ {
				at := j + step*k
				if encode {
					v := sub32(le32(src, p+at), origin)
					acc = acc | (v << bit)
					bit += width
					if bit >= 32 {
						put32(dst, q+slot, acc)
						slot += step
						bit -= 32
						acc = shr(v, width-bit)
					}
				} else {
					value := shr(le32(src, p+slot), bit)
					bit += width
					if bit >= 32 {
						slot += step
						bit -= 32
						if bit > 0 {
							value = value | (le32(src, p+slot) << (width - bit))
						}
					}
					put32(dst, q+at, add32(origin, value&((1<<width)-1)))
				}
			}
			if bit > 0 {
				if encode {
					put32(dst, q+slot, acc)
				} else if shr(le32(src, p+slot), bit) != 0 {
					bad3()
				}
			}
		}
		if encode {
			p += step * rows
			q += step * words
		} else {
			p += step * words
			q += step * rows
		}
		n -= step * rows
	}
	copy3(src, p, dst, q, n)
}

func template3(s []byte, dst []byte, n int) {
	if n < 768 || len(s) < 16 {
		bad3()
	}
	fields := get8(s, 9)
	prefix := le16(s, 10)
	rows := le32(s, 12)
	if fields < 1 || fields > 32 || prefix > len(s)-16 || rows < 4 || rows > div3(n, fields) {
		bad3()
	}
	p := 16 + prefix
	t := prefix
	expand := len(dst) != 0
	if expand {
		copy3(s, 16, dst, 0, prefix)
	}
	starts := make([]int, fields)
	codes := make([]int, fields)
	worst := 0
	for i := 0; i < fields; i++ {
		if len(s)-p < 2 {
			bad3()
		}
		codes[i] = le16(s, p)
		p += 2
		starts[i] = p
		width := codes[i] & 32767
		if width > len(s)-p {
			bad3()
		}
		p += width
		worst += width + 9 - (codes[i]>>15)*4
	}
	slack := max(16, fields*5)
	for row := 0; row < rows; row++ {
		if len(s)-p < slack || n-t < worst+slack {
			bad3()
		}
		for i := 0; i < fields; i++ {
			v := get8(s, p)
			p++
			if codes[i] >= 32768 {
				if v > 1 {
					bad3()
				}
				if expand {
					if v == 0 {
						put32(dst, t, 0x65757274)
					} else {
						put32(dst, t, 0x736c6166)
						put8(dst, t+4, 101)
					}
				}
				t += 4 + v
			} else {
				if v == 255 {
					v = le32(s, p)
					p += 4
					if v < 4080 || v > 999999999 {
						bad3()
					}
				} else if v >= 240 {
					v = (v-240)*256 + 240 + get8(s, p)
					p++
				}
				factor := 1
				for factor*10 <= v {
					factor *= 10
				}
				for factor != 0 {
					if expand {
						put8(dst, t, 48+div3(v, factor))
					}
					t++
					v = v % factor
					factor = div3(factor, 10)
				}
			}
			width := codes[i] & 32767
			if expand {
				copy3(s, starts[i], dst, t, width)
			}
			t += width
		}
	}
	if len(s)-p < slack || len(s)-p != n-t {
		bad3()
	}
	if expand {
		copy3(s, p, dst, t, n-t)
	}
}

// An empty destination requests structural validation before high-ratio allocation.
func readFrame3(s []byte, dst []byte, n int) {
	mode := get8(s, 8)
	size := len(s) - 9
	expand := len(dst) != 0
	if mode == 0 {
		copy3(s, 9, dst, 0, n)
	} else if mode == 1 || mode == 11 {
		if size < 4 || (mode == 11 && (n < 4096 || n >= 65536)) {
			bad3()
		}
		step := 3
		if mode == 11 {
			step = 2
		}
		commands3(s, 9, len(s)-4, le32(s, len(s)-4), step, dst, 0, n)
	} else if mode == 2 {
		if size > 512 || size > (n>>1) {
			bad3()
		}
		if expand {
			copy3(s, 9, dst, 0, size)
			repeat3(dst, size, size, n-size)
		}
	} else if mode == 5 {
		if size < 4 {
			bad3()
		}
		stride := le16(s, 9)
		prefix := le16(s, 11)
		if stride < 9 || stride > 512 || prefix < 8 || prefix >= stride || n%stride != 0 {
			bad3()
		}
		width := stride - prefix
		if size-4-prefix != div3(n, stride)*width {
			bad3()
		}
		if expand {
			p := 13 + prefix
			for i := 0; i < n; i += stride {
				copy3(s, 13, dst, i, prefix)
				copy3(s, p, dst, i+prefix, width)
				p += width
			}
		}
	} else if mode == 6 {
		blocks3(s, dst, n)
	} else if mode == 9 {
		template3(s, dst, n)
	} else {
		base := 0
		if n%4 != 0 {
			bad3()
		}
		if mode == 7 || mode == 8 {
			if n < 68 {
				bad3()
			}
			base = 4
			mode -= 4
			if expand {
				put32(dst, 0, (n-4)>>2)
			}
		}
		if mode == 3 {
			if size != 8 {
				bad3()
			}
			if expand {
				v := le32(s, 9)
				step := le32(s, 13)
				for i := base; i < n; i += 4 {
					put32(dst, i, v)
					v = add32(v, step)
				}
			}
		} else {
			width := get8(s, 9)
			if width == 0 || width > 30 || size != columnSize3(n-base, width) {
				bad3()
			}
			if expand {
				columns3(s, 14, dst, base, n-base, width, le32(s, 10), false)
			}
		}
	}
}

// Extensions use one byte up to 254 and an escaped little-endian int thereafter.
func writeExtra3(t []byte, p int, value int) int {
	put8(t, p, min(value, 255))
	if value < 255 {
		return p + 1
	}
	put32(t, p+1, value)
	return p + 5
}

// The first sixteen probes run in groups of four. All four slots are updated
// even when the first position matches, since a match advances at least four bytes.
func match3(s []byte, base int, n int, t []byte, start int, step int) int {
	bits := 14
	shift := 16
	if step == 4 {
		bits = 15
		shift = 8
	} else if n < 1024 {
		bits = 9
	} else if n < 4096 {
		bits = 10
	}
	table := make([]int, 1<<bits)
	p := 1
	anchor := 0
	data := start
	limit := start + n
	cmd := limit
	stop := n - 24
	for p <= stop {
		distance := 0
		misses := 0
		groups := 4
		for p <= stop && distance == 0 {
			probes := 1
			if groups > 0 {
				probes = 4
			}
			first := p
			for k := 0; k < probes; k++ {
				pos := first + k
				hash := hash3(s, base+pos, bits, shift)
				d := (pos - table[hash]) & 65535
				table[hash] = pos
				if distance == 0 && d != 0 && le32(s, base+pos) == le32(s, base+pos-d) {
					distance = d
					p = pos
				}
			}
			if distance == 0 {
				if groups > 0 {
					p += 4
					groups--
				} else {
					skip := 1 + (misses>>4)*4
					if step == 2 {
						skip = (misses >> 4) | 1
					}
					misses++
					p += skip
				}
			}
		}
		if distance == 0 {
			break
		}
		length := 4
		for p+length < n-5 && get8(s, base+p+length) == get8(s, base+p+length-distance) {
			length++
		}
		for p > anchor && p > distance && get8(s, base+p-1) == get8(s, base+p-1-distance) {
			p--
			length++
		}
		lit := p - anchor
		reserve := 32
		if step == 3 {
			reserve = 24
		}
		if cmd-data-lit < reserve {
			return 0
		}
		if step == 2 && length < 6 {
			p += length
			continue
		}
		cmd -= step
		litMax := 255
		runMax := 259
		if step == 2 {
			litMax = 7
			runMax = 21
			high := (distance - 1) >> 8
			tag := min(lit, 7) + 8*min(length-6, 15)
			if high != 0 {
				tag += 128
				put8(t, data, high)
				data++
			}
			put8(t, cmd, distance-1)
			put8(t, cmd+1, tag)
		} else if step == 3 {
			litMax = 15
			runMax = 19
			put8(t, cmd, min(lit, 15)+16*min(length-4, 15))
			put8(t, cmd+1, distance)
			put8(t, cmd+2, distance>>8)
		} else {
			put8(t, cmd, distance-1)
			put8(t, cmd+1, (distance-1)>>8)
			put8(t, cmd+2, min(lit, 255))
			put8(t, cmd+3, min(length-4, 255))
		}
		if lit >= litMax {
			data = writeExtra3(t, data, lit-litMax)
		}
		if length >= runMax {
			data = writeExtra3(t, data, length-runMax)
		}
		copy3(s, base+anchor, t, data, lit)
		data += lit
		p += length
		anchor = p
		if p <= stop {
			back := p - 1
			if step == 2 {
				back = p - 3
			}
			table[hash3(s, base+back, bits, shift)] = back
			if step == 2 {
				table[hash3(s, base+back+1, bits, shift)] = back + 1
			}
		}
	}
	tail := n - anchor
	if cmd-data-tail <= 4 {
		return 0
	}
	copy3(s, base+anchor, t, data, tail)
	data += tail
	count := limit - cmd
	if step != 4 {
		copy3(t, cmd, t, data, count)
		data += count
	}
	put32(t, data, count)
	return data + 4 - start
}

func deltaWins3(s []byte, n int) bool {
	if n < 16384 {
		return false
	}
	hist := make([]int, 768)
	for j := 1; j <= 4; j++ {
		start := div3(j*(n-512), 5) & 2147483646
		for i := start; i < start+512; i++ {
			hist[get8(s, i)]++
			delta := (get8(s, i) - get8(s, i-2)) & 255
			hist[256+(i&1)*256+delta]++
		}
	}
	gain := 1740.8
	for i := 0; i < 256; i++ {
		gain += logScore(hist[256+i]) + logScore(hist[512+i]) - logScore(hist[i])
	}
	return gain > 0
}

// Merge the two lowest-weight leaves or internal nodes, then clamp to eleven bits.
func packPrefix3(s []byte, base int, n int, t []byte, start int) int {
	if n < 1024 {
		return 0
	}
	hist := make([]int, 256)
	if n >= 8192 {
		for j := 1; j <= 4; j++ {
			pos := base + div3(j*(n-256), 5)
			for i := 0; i < 256; i++ {
				hist[get8(s, pos+i)]++
			}
		}
		collisions := 0
		for i := 0; i < 256; i++ {
			collisions += hist[i] * hist[i]
			hist[i] = 0
		}
		if collisions < 12000 {
			return 0
		}
	}
	for i := 0; i < n; i++ {
		hist[get8(s, base+i)]++
	}
	order := make([]int, 256)
	count := 0
	peak := 0
	for i := 0; i < 256; i++ {
		if hist[i] > 0 {
			order[count] = hist[i]*256 + i
			count++
			peak = max(peak, hist[i])
		}
	}
	if count < 2 || (count == 256 && peak*128 < n) {
		return 0
	}
	sort3(order, count)
	weight := make([]int, 512)
	tree := make([]int, 512)
	for i := 0; i < count; i++ {
		weight[i] = order[i] >> 8
	}
	leaf := 0
	parent := count
	last := count*2 - 2
	for node := count; node <= last; node++ {
		for k := 0; k < 2; k++ {
			pick := parent
			if parent == node || (leaf < count && weight[leaf] <= weight[parent]) {
				pick = leaf
				leaf++
			} else {
				parent++
			}
			tree[pick] = node
			weight[node] += weight[pick]
		}
	}
	for node := last - 1; node >= count; node-- {
		tree[node] = tree[tree[node]] + 1
	}
	widths := make([]int, 12)
	occupied := 0
	for i := 0; i < count; i++ {
		w := min(11, 1+tree[tree[i]])
		widths[w]++
		occupied += 1 << (11 - w)
	}
	for occupied > 2048 {
		j := 10
		for widths[j] == 0 {
			j--
		}
		widths[j]--
		widths[j+1] += 2
		widths[11]--
		occupied--
	}
	codes := make([]int, 12)
	next := 0
	for i := 1; i <= 11; i++ {
		codes[i] = next
		next = (next + widths[i]) * 2
	}
	bits := 0
	width := 11
	lens := make([]int, 256)
	for i := 0; i < count; i++ {
		for widths[width] == 0 {
			width--
		}
		widths[width]--
		lens[order[i]&255] = width
		bits += width * weight[i]
	}
	if ((bits+7)>>3)+201 >= n-((84*n)>>8) {
		return 0
	}
	table := make([]int, 256)
	for i := 0; i < 256; i++ {
		w := lens[i]
		if w > 0 {
			table[i] = reverse3(codes[w], w)
			codes[w]++
		}
		if (i & 1) == 0 {
			put8(t, start+(i>>1), w+16*lens[i+1])
		}
	}
	lane := div3(n, 13)
	p := start + 176
	for k := 0; k < 13; k++ {
		first := p
		acc := 0
		used := 0
		end := (k + 1) * lane
		if k == 12 {
			end = n
		}
		for i := k * lane; i < end; i++ {
			sym := get8(s, base+i)
			acc = acc | (table[sym] << used)
			used += lens[sym]
			for used >= 8 {
				put8(t, p, acc)
				p++
				acc = acc >> 8
				used -= 8
			}
		}
		if used != 0 {
			put8(t, p, acc)
			p++
		}
		if k < 12 {
			put32(t, start+128+4*k, p-first)
		}
	}
	for k := 0; k < 7; k++ {
		put8(t, p+k, 0)
	}
	return p + 7 - start
}

func packLengths3(s []byte, base int, n int, t []byte, start int) int {
	if n < 128 {
		return 0
	}
	count := n - n%16
	pos := count >> 1
	for i := 0; i < count; i += 16 {
		if pos > n-16 {
			return 0
		}
		for j := 0; j < 8; j++ {
			a := min(15, get8(s, base+i+j))
			b := min(15, get8(s, base+i+j+8))
			put8(t, start+(i>>1)+j, a+b*16)
		}
		for j := 0; j < 16; j++ {
			value := get8(s, base+i+j)
			if value >= 15 {
				put8(t, start+pos, value)
				pos++
			}
		}
	}
	if pos >= count-8 {
		return 0
	}
	copy3(s, base+count, t, start+pos, n-count)
	pos += n - count
	put32(t, start+pos, 0)
	put32(t, start+pos+4, 0)
	return pos + 8
}

func writeStream3(s []byte, base int, n int, t []byte, p int, plane int) int {
	if p == 0 || len(t)-p < n+4 {
		return 0
	}
	size := 0
	if plane < 0 {
		size = packPrefix3(s, base, n, t, p+4)
	} else if plane >= 2 {
		size = -packLengths3(s, base, n, t, p+4)
	}
	put32(t, p, size)
	if size == 0 {
		copy3(s, base, t, p+4, n)
		size = n
	}
	return p + 4 + max(size, -size)
}

func writeBlocks3(s []byte, t []byte) int {
	n := len(s)
	size := min(n, 1048576)
	tmp := make([]byte, size)
	plane := make([]byte, size)
	p := 9
	base := 0
	for base < n {
		size = min(n-base, 1048576)
		packed := 0
		if size >= 32 {
			packed = match3(s, base, size, tmp, 0, 4)
		}
		if len(t)-p < 8 {
			return 0
		}
		count := 0
		data := size
		if packed == 0 {
			copy3(s, base, tmp, 0, size)
		} else {
			data = packed - 4
			count = le32(tmp, data)
		}
		put32(t, p+4, count)
		if deltaWins3(tmp, data) {
			put32(t, p, data-2147483647-1)
			mid := (data + 1) >> 1
			for j := 0; j < 2; j++ {
				prev := 0
				for i := j; i < data; i += 2 {
					v := get8(tmp, i)
					put8(plane, mid*j+(i>>1), v-prev)
					prev = v
				}
			}
			p = writeStream3(plane, 0, mid, t, p+8, -1)
			p = writeStream3(plane, mid, data-mid, t, p, -1)
		} else {
			put32(t, p, data)
			p = writeStream3(tmp, 0, data, t, p+8, -1)
		}
		if p == 0 {
			return 0
		}
		if count > 0 {
			width := count >> 2
			for j := 0; j < 4; j++ {
				for i := 0; i < width; i++ {
					put8(plane, i, get8(tmp, size-count+4*i+j))
				}
				p = writeStream3(plane, 0, width, t, p, j)
				if p == 0 {
					return 0
				}
			}
		}
		base += size
	}
	if p >= len(t) {
		return 0
	}
	put8(t, 8, 6)
	return p
}

func equal3(s []byte, a int, b int, n int) bool {
	for i := 0; i < n; i++ {
		if get8(s, a+i) != get8(s, b+i) {
			return false
		}
	}
	return true
}

func flag3(s []byte, p int) int {
	if le32(s, p) == 0x65757274 {
		return 4
	}
	if le32(s, p) == 0x736c6166 && get8(s, p+4) == 101 {
		return 5
	}
	return 0
}

func digit3(v int) bool {
	return v >= 48 && v <= 57
}

// Find a repeating sequence of decimal or boolean values separated by fixed text.
// Only emit a template after verifying every selected field and delimiter.
func writeTemplate3(s []byte, t []byte) int {
	n := len(s)
	for i := 0; i < 8; i++ {
		if get8(s, i) >= 128 {
			return 0
		}
	}
	digits := 0
	for i := 0; i < 128; i++ {
		if digit3(get8(s, i)) {
			digits++
		}
	}
	if digits < 3 {
		return 0
	}
	start := make([]int, 97)
	end := make([]int, 97)
	flag := make([]int, 97)
	count := 0
	at := 0
	for at < min(n-16, 2048) && count < 97 {
		start[count] = at
		if digit3(get8(s, at)) {
			for digit3(get8(s, at)) {
				at++
				if at-start[count] > 9 {
					return 0
				}
			}
		} else {
			size := flag3(s, at)
			if size == 0 {
				at++
				continue
			}
			at += size
			flag[count] = 1
		}
		end[count] = at
		count++
	}
	for width := 1; 3*width < count; width++ {
		fits := true
		for j := 0; j < 2*width; j++ {
			k := j + width
			chars := start[j+1] - end[j]
			if flag[j] != flag[k] || start[k+1]-end[k] != chars || !equal3(s, end[j], end[k], chars) {
				fits = false
				break
			}
		}
		if !fits {
			continue
		}
		vars := make([]int, 33)
		fields := 0
		for j := 0; j < width; j++ {
			size := end[j] - start[j]
			for r := 1; r < min(div3(count, width), 8); r++ {
				index := j + r*width
				if end[index]-start[index] != size || !equal3(s, start[j], start[index], size) {
					vars[fields] = j
					fields++
					break
				}
			}
		}
		if fields == 0 {
			return 0
		}
		vars[fields] = vars[0] + width
		prefix := start[vars[0]]
		worst := 0
		p := prefix
		q := 16 + prefix
		put8(t, 8, 9)
		put8(t, 9, fields)
		put8(t, 10, prefix)
		put8(t, 11, prefix>>8)
		copy3(s, 0, t, 16, prefix)
		for j := 0; j < fields; j++ {
			k := vars[j]
			chars := start[vars[j+1]] - end[k]
			if len(t)-q < chars+2 {
				return 0
			}
			put8(t, q, chars)
			put8(t, q+1, (chars>>8)+128*flag[k])
			copy3(s, end[k], t, q+2, chars)
			q += 2 + chars
			worst += chars + 9 - flag[k]*4
		}
		rows := 0
		for n-p >= worst+max(16, 5*fields) {
			if len(t)-q < fields*5 {
				return 0
			}
			for j := 0; j < fields; j++ {
				k := vars[j]
				if flag[k] != 0 {
					size := flag3(s, p)
					if size == 0 {
						return 0
					}
					put8(t, q, size-4)
					q++
					p += size
				} else {
					first := p
					v := 0
					for digit3(get8(s, p)) {
						if p-first == 9 {
							return 0
						}
						v = v*10 + get8(s, p) - 48
						p++
					}
					if p == first || (p-first > 1 && get8(s, first) == 48) {
						return 0
					}
					if v < 240 {
						put8(t, q, v)
						q++
					} else if v < 4080 {
						put8(t, q, 240+((v-240)>>8))
						put8(t, q+1, v-240)
						q += 2
					} else {
						put8(t, q, 255)
						put32(t, q+1, v)
						q += 5
					}
				}
				chars := start[vars[j+1]] - end[k]
				if !equal3(s, p, end[k], chars) {
					return 0
				}
				p += chars
			}
			rows++
		}
		if rows < 4 || len(t)-q <= n-p {
			return 0
		}
		put32(t, 12, rows)
		copy3(s, p, t, q, n-p)
		return q + (n - p)
	}
	return 0
}

func structured3(s []byte, t []byte) int {
	n := len(s)
	for stride := 1; stride <= min(n>>1, 512); stride++ {
		if !equal3(s, 0, stride, 8) {
			continue
		}
		common := 8
		for common < n-stride && get8(s, common) == get8(s, stride+common) {
			common++
		}
		if common == n-stride {
			put8(t, 8, 2)
			copy3(s, 0, t, 9, stride)
			return 9 + stride
		}
		if stride < 9 || n%stride != 0 || n < 4*stride {
			break
		}
		prefix := 8
		for prefix < min(stride, common) && get8(s, prefix) == get8(s, 2*stride+prefix) {
			prefix++
		}
		width := stride - prefix
		if width == 0 || (prefix*2 < stride && width > 32) {
			break
		}
		p := 13 + prefix
		put32(t, 9, stride+(prefix<<16))
		copy3(s, 0, t, 13, prefix)
		fits := true
		for i := 0; i < n; i += stride {
			if !equal3(s, 0, i, prefix) {
				fits = false
				break
			}
			copy3(s, i+prefix, t, p, width)
			p += width
		}
		if fits {
			put8(t, 8, 5)
			return p
		}
		break
	}
	if n%4 == 0 {
		base := 0
		if n >= 68 && le32(s, 0) == (n>>2)-1 {
			base = 4
		}
		first := le32(s, base)
		step := sub32(le32(s, base+4), first)
		v := first
		i := base
		for i < n && le32(s, i) == v {
			i += 4
			v = add32(v, step)
		}
		if i == n && (step != 0 || base != 0) {
			put8(t, 8, 3+base)
			put32(t, 9, first)
			put32(t, 13, step)
			return 17
		}
		low := first
		high := first
		bound := 65536
		if n-base >= 512 {
			bound = 1 << 30
		}
		end := n - ((n - base) & 15)
		for j := base; j < end; j += 4 {
			value := le32(s, j)
			low = min(low, value)
			high = max(high, value)
			if sub32(high, low) < 0 || sub32(high, low) >= bound {
				break
			}
		}
		span := sub32(high, low)
		if span > 0 && span < bound {
			width := 1
			for (span >> width) != 0 {
				width++
			}
			size := columnSize3(n-base, width)
			if size < n-base {
				put8(t, 8, 4+base)
				put8(t, 9, width)
				put32(t, 10, low)
				columns3(s, base, t, 14, n-base, width, low, true)
				return 9 + size
			}
		}
	}
	if n >= 768 {
		return writeTemplate3(s, t)
	}
	return 0
}

func writeFrame3(s []byte, t []byte) int {
	n := len(s)
	put32(t, 0, 0x334d554c)
	put32(t, 4, n)
	if n >= 64 {
		size := structured3(s, t)
		if size != 0 {
			return size
		}
	}
	if n >= 65536 {
		size := writeBlocks3(s, t)
		if size != 0 {
			return size
		}
	} else if n >= 32 {
		step := 3
		mode := 1
		if n >= 4096 {
			step = 2
			mode = 11
		}
		size := match3(s, 0, n, t, 9, step)
		if size != 0 {
			put8(t, 8, mode)
			return size + 9
		}
	}
	put8(t, 8, 0)
	copy3(s, 0, t, 9, n)
	return n + 9
}
