#include "recognition.h"
#include "ppocrv5_dict.h"
#include "kodict.h"
#include <net.h>
#include <datareader.h>
#include <algorithm>
#include <atomic>
#include <cmath>
#include <mutex>
#include <stdexcept>

namespace ink {
namespace {
std::atomic<uint64_t> generation{1};
std::mutex single;
void check(uint64_t id) {
    if (id != generation.load()) throw std::runtime_error("cancelled");
}
void load(ncnn::Net & net, Bytes layout, Bytes weights) {
    if (layout.count > 40960 || !layout.count || !weights.count || weights.count > 9000000 ||
        reinterpret_cast<uintptr_t>(weights.p) % 4) throw std::runtime_error("assets");
    net.opt.num_threads = 1;
    net.opt.use_fp16_arithmetic = false;
    net.opt.use_fp16_packed = false;
    net.opt.use_fp16_storage = false;
    net.opt.use_packing_layout = true;
    std::vector<unsigned char> spec(layout.p, layout.p + layout.count);
    spec.push_back(0);
    const unsigned char * param = spec.data(), * data = weights.p;
    ncnn::DataReaderFromMemory a(param, spec.size()), b(data, weights.count);
    if (net.load_param(a) || net.load_model(b)) throw std::runtime_error("network");
}
ncnn::Mat infer(ncnn::Net & net, const ncnn::Mat & in) {
    auto run = net.create_extractor();
    ncnn::Mat out;
    if (run.input("in0", in) || run.extract("out0", out) || out.empty() ||
        out.elempack != 1 || out.elemsize != sizeof(float)) throw std::runtime_error("inference");
    return out;
}
struct Rect { int x, y, w, h; };
std::vector<Rect> find(uint64_t id, const unsigned char * rgba, int w, int h, ncnn::Net & detector) {
    const double scale = std::min(1.0, 1152.0 / std::max(w,h));
    const int sw = int(std::round(w * scale)), sh = int(std::round(h * scale));
    const int ew = (32-sw%32)%32, eh = (32-sh%32)%32;
    auto rgb = ncnn::Mat::from_pixels_resize(rgba,ncnn::Mat::PIXEL_RGBA2BGR,w,h,sw,sh);
    ncnn::Mat pad;
    if (rgb.empty()) throw std::runtime_error("pixels");
    ncnn::copy_make_border(rgb,pad,eh/2,eh-eh/2,ew/2,ew-ew/2,ncnn::BORDER_CONSTANT,114.f);
    if (pad.empty()) throw std::runtime_error("pixels");
    const float mean[] = {123.675f,116.28f,103.53f};
    const float norm[] = {1.f/58.395f,1.f/57.12f,1.f/57.375f};
    pad.substract_mean_normalize(mean,norm);
    auto map = infer(detector,pad);
    check(id);
    const int cols = map.w, rows = map.h;
    if (cols != sw+ew || rows != sh+eh || map.c != 1) throw std::runtime_error("map");
    const float * p = map;
    std::vector<unsigned char> seen(cols*rows);
    std::vector<int> fifo;
    std::vector<Rect> boxes;
    for (int seed=0;seed<cols*rows;++seed) {
        if (seen[seed] || !(p[seed] > .30f)) continue;
        int x0=cols,x1=0,y0=rows,y1=0;
        float sum=0;
        fifo.clear();
        fifo.push_back(seed);
        seen[seed]=1;
        for(size_t i=0;i<fifo.size();++i) {
            const int k=fifo[i],x=k%cols,y=k/cols;
            sum+=p[k];
            x0=std::min(x0,x); x1=std::max(x1,x);
            y0=std::min(y0,y); y1=std::max(y1,y);
            for(int yy=std::max(0,y-1);yy<=std::min(rows-1,y+1);++yy)
                for(int xx=std::max(0,x-1);xx<=std::min(cols-1,x+1);++xx) {
                    const int t=yy*cols+xx;
                    if(!seen[t] && p[t]>.30f){seen[t]=1;fifo.push_back(t);}
                }
        }
        const int bw=x1+1-x0,bh=y1+1-y0;
        if (std::min(bw,bh)<3 || std::max(bw,bh)<8 || fifo.size()<16 ||
            sum < .61f*fifo.size() || fifo.size()<.20f*bw*bh) continue;
        const float border=std::min(bw,bh)*.48f;
        int l=std::max(0,int(std::floor((x0-ew/2-border)*w/sw)));
        int t=std::max(0,int(std::floor((y0-eh/2-border)*h/sh)));
        int r=std::min(w,int(std::ceil((x1+1-ew/2+border)*w/sw)));
        int b=std::min(h,int(std::ceil((y1+1-eh/2+border)*h/sh)));
        if(r-l>=6 && b-t>=6 && (r-l)*(b-t)<w*h*.34f) boxes.push_back({l,t,r-l,b-t});
        if (boxes.size()>=240) break;
    }
    return boxes;
}

Line decode(const unsigned char * rgba,int w,int h,const Rect & box,ncnn::Net & net,bool korean=false) {
    const bool vertical=box.h>box.w*1.8f;
    const int rw=vertical ? box.h:box.w, rh=vertical ? box.w:box.h;
    const int target=std::clamp(int(std::round(48.f*rw/rh)),24,1152);
    ncnn::Mat words;
    if (!vertical) {
        words=ncnn::Mat::from_pixels_roi_resize(rgba,ncnn::Mat::PIXEL_RGBA2BGR,w,h,
                                                box.x,box.y,box.w,box.h,target,48);
    } else {
        // Rotate columns anticlockwise so the top becomes the left edge for the CTC decoder.
        std::vector<unsigned char> rotated(rw*rh*3);
        for (int yy=0;yy<rh;yy++) for (int xx=0;xx<rw;xx++) {
            const auto src=rgba+((box.y+xx)*w+box.x+rh-1-yy)*4;
            const auto dst=rotated.data()+(yy*rw+xx)*3;
            dst[0]=src[2];dst[1]=src[1];dst[2]=src[0];
        }
        words=ncnn::Mat::from_pixels_resize(rotated.data(),ncnn::Mat::PIXEL_BGR,rw,rh,target,48);
    }
    if(words.empty()) throw std::runtime_error("crop");
    const float mean[]={127.5f,127.5f,127.5f};
    const float norm[]={1.f/127.5f,1.f/127.5f,1.f/127.5f};
    words.substract_mean_normalize(mean,norm);
    const auto out=infer(net,words);
    auto dict=korean ? ko_dict : character_dict;
    int dictSize=korean ? ko_size : character_dict_size;
    if (out.w!=dictSize+2 || out.h<1 || out.h>600) throw std::runtime_error("vocab");
    int prev=0,count=0;
    float sum=0;
    std::string text;
    for(int i=0;i<out.h;i++){
        const float * row=out.row(i);
        const int token=int(std::max_element(row,row+out.w)-row);
        if (token && token!=prev){
            text+=token>dictSize?" ":dict[token-1];
            count++;
            sum+=row[token];
        }
        prev=token;
    }
    return {box.x,box.y,box.w,box.h,count?sum/count:0,text};
}
} // namespace

uint64_t ticket() noexcept { return generation.load(); }
void cancel() noexcept { ++generation; }
std::vector<Line> recognize(uint64_t id,Bytes rgba,int width,int height,const Models & m) {
    if (width<48 || height<48 || width>2500 || height>2500 || width*height>3100000 ||
        rgba.count!=size_t(width)*height*4 || !rgba.p) throw std::runtime_error("input");
    std::lock_guard<std::mutex> guard(single);
    check(id);
    std::vector<Rect> boxes;
    {
        ncnn::Net detector;
        load(detector,m.detector,m.detWeights);
        boxes=find(id,rgba.p,width,height,detector);
    }
    check(id);
    std::vector<Line> result;
    if (boxes.empty()) return result;
    ncnn::Net reader, korean;
    bool koReady=false;
    load(reader,m.reader,m.recWeights);
    for (const auto & box:boxes) {
        check(id);
        Line line=decode(rgba.p,width,height,box,reader);
        if (line.score < .84f || line.text.size() <= 1) {
            if (!koReady) { load(korean,m.korean,m.koWeights); koReady=true; }
            Line other=decode(rgba.p,width,height,box,korean,true);
            bool hangul=false;
            for (unsigned char c:other.text) if (c>=0xea && c<=0xed) hangul=true;
            if (hangul && other.score>.67f && other.score>line.score) line=std::move(other);
        }
        if (line.score>=.63f && !line.text.empty()) result.push_back(std::move(line));
    }
    check(id);
    return result;
}
}
