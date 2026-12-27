// Host probe uses the identical engine and hand-authored, non-personal test phrases only.
#include "translator.h"
#include <iostream>
#include <chrono>
#include <thread>
#include <stdexcept>
#include <vector>
#include <algorithm>
using Clock=std::chrono::steady_clock;
struct Case {std::string lang, line; std::vector<std::string> words;};
int main(int argc, char **argv) {
    if (argc != 2) return 2;
    const std::string path = argv[1];
    const std::vector<Case> phrases = {
        {"简体中文","明日の朝、駅の前で会いましょう。",{"明","站"}},
        {"简体中文","Wait for me by the blue door.",{"蓝","门","等"}},
        {"简体中文","이 책은 어디에서 샀어요?",{"书","买"}},
        {"英语","我们一起去海边吧！",{"beach|sea|coast"}},
        {"日语","Where is the library?",{"図書館"}},
        {"简体中文","Let's meet at the bookstore tomorrow. I have something very important to tell you, so please do not forget to bring the letter that arrived at your house yesterday.",{"明","书店","信"}},
        {"简体中文","あの子は…もう帰ったの？",{"回|走"}},
        {"简体中文","今すぐ電車に乗らないと、間に合わないよ！",{"车|电车","赶|来不及"}},
        {"简体中文","潮が引いたら、灯台へ行こう。",{"潮","灯塔"}},
        {"简体中文","道が見える！",{"路|道"}},
        {"简体中文","待って！",{"等"}},
        {"简体中文","もうすぐだ。",{"快|马上|就|即将"}},
        {"简体中文","A letter from the sea.",{"信","海"}},
        {"简体中文","Do you know who sent it?",{"谁"}},
        {"简体中文","Look at that light!",{"看","光|灯"}},
        {"简体中文","바람이 불어요.",{"风"}},
        {"简体中文","같이 가요!",{"一起"}}
    };
    auto run = [&](const Case & p) {
        auto t=Clock::now();
        auto result=shelf::translate(shelf::ticket(),path,p.lang,p.line);
        std::cout << p.lang << " | " << p.line << " => " << result << " ("
                  << std::chrono::duration_cast<std::chrono::milliseconds>(Clock::now()-t).count() << " ms)" << std::endl;
        return result;
    };
    try {
        int ok=0;
        std::string first;
        for(const auto& p:phrases) {
            auto result=run(p);
            if(first.empty()) first=result;
            std::transform(result.begin(),result.end(),result.begin(),[](unsigned char c){return char(c>='A'&&c<='Z'? c+32:c);});
            bool pass=true;
            for(auto word:p.words) {
                bool found=false;
                for (auto next=word.find('|');;next=word.find('|')) {
                    if(result.find(word.substr(0,next))!=std::string::npos) {found=true;break;}
                    if(next==std::string::npos) break;
                    word=word.substr(next+1);
                }
                pass=pass && found;
            }
            ok += pass;
        }
        const auto old=shelf::ticket();
        shelf::cancel();
        try {shelf::translate(old,path,"英语","测试");return 3;} catch (std::runtime_error & e) {
            if(std::string(e.what())!="cancelled") throw;
        }
        std::string reason;
        auto token=shelf::ticket();
        std::thread live([&]() {
            try {shelf::translate(token,path,phrases[5].lang,phrases[5].line);}
            catch(std::runtime_error &e){reason=e.what();}
        });
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
        shelf::cancel();
        live.join();
        std::cout<<"cancel: "<<reason<<std::endl;
        if(reason!="cancelled" || run(phrases[0])!=first) return 4;
        shelf::release(shelf::cancel());
        if(run(phrases[0])!=first) return 5;
        shelf::release(shelf::cancel());
        std::cout<<"keywords "<<ok<<"/"<<phrases.size()<<", cancel x2, repeat, release/reload OK"<<std::endl;
        return ok==int(phrases.size())?0:6;
    }catch(const std::exception& e){
        std::cerr << "FAIL " << e.what() << std::endl;
        shelf::release(shelf::cancel());return 1;
    }
}
