from pathlib import Path
import sys,re
base=Path(__file__).resolve().parent
sys.path.insert(0,str(base/'pkgs'))
import ctranslate2,sentencepiece
def translate(text,pair):
    folder=base/pair
    sp=sentencepiece.SentencePieceProcessor(model_file=str(folder/'sentencepiece.model'))
    engine=ctranslate2.Translator(str(folder/'model'),device="cpu",inter_threads=1,intra_threads=3,compute_type="int8")
    def paragraph(s):
        parts=[]
        for piece in re.split(r'(?<=[.!?])\s+(?=[А-ЯA-ZЁ])',s.strip()):
            toks=sp.encode(piece,out_type=str)
            while toks:
                n=min(len(toks),220)
                if n<len(toks):
                    n=next((k for k in range(n,150,-1) if toks[k].startswith('▁')),n)
                res=engine.translate_batch([toks[:n]],beam_size=3,max_decoding_length=400)[0]
                parts.append(''.join(res.hypotheses[0]).replace('▁',' ').strip())
                toks=toks[n:]
        return ' '.join(parts)
    return '\n'.join(map(paragraph,text.splitlines()))
if __name__=="__main__":
    assert sys.argv[1] in ('ru_en','en_ru')
    sys.stdout.buffer.write(translate(sys.stdin.buffer.read(48000).decode('utf-8-sig'),sys.argv[1]).encode('utf-8'))
