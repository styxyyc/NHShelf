#include "recognition.h"
#include <vector>
#include <fstream>
#include <iostream>
#include <chrono>
#include <stdexcept>

using Buffer=std::vector<unsigned char>;
static Buffer read(const std::string & path) {
    std::ifstream f(path, std::ios::binary|std::ios::ate);
    if (!f || f.tellg()>15000000) throw std::runtime_error("read");
    Buffer data(f.tellg());
    f.seekg(0);
    if (!f.read(reinterpret_cast<char *>(data.data()),data.size())) throw std::runtime_error("data");
    return data;
}
static ink::Bytes byteView(const Buffer & data, size_t skip=0) {return {data.data()+skip, data.size()-skip};}

int main(int argc,char **argv) {
    if(argc<3)return 2;
    try{
        const std::string base=std::string(argv[1])+"/";
        const auto a=read(base+"det.param"),b=read(base+"det.bin"),c=read(base+"rec.param"),d=read(base+"rec.bin");
        const auto k=read(base+"ko.param"),l=read(base+"ko.bin");
        ink::Models weights={byteView(a),byteView(b),byteView(c),byteView(d),byteView(k),byteView(l)};
        for (int i=2;i<argc;i++){
            auto data=read(argv[i]);
            if(data.size()<4)return 2;
            int w=data[0]*256+data[1],h=data[2]*256+data[3];
            auto start=std::chrono::steady_clock::now();
            auto rows=ink::recognize(ink::ticket(),byteView(data,4),w,h,weights);
            std::cout << "PAGE\t" << w << "\t" << h << "\t" << rows.size() << "\t"
                      << std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now()-start).count() << "\n";
            for(auto & row:rows){
                std::cout<<row.x<<"\t"<<row.y<<"\t"<<row.width<<"\t"<<row.height<<"\t"<<row.score<<"\t"<<row.text<<"\n";
            }
            std::cout.flush();
        }
        return 0;
    }catch(const std::exception& e){std::cerr<<"OCR_ERROR "<<e.what()<<std::endl;return 1;}
}
