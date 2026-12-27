#include <napi/native_api.h>
#include "recognition.h"
#include <memory>

namespace {
struct Job {
    napi_env env{};
    napi_async_work work{};
    napi_deferred done{};
    napi_ref retained[7]{};
    ink::Bytes pixels{};
    int32_t w{},h{};
    ink::Models models{};
    uint64_t token{};
    std::vector<ink::Line> results;
    bool failed = false;
    ~Job() {
        if (!env) return;
        for (auto ref:retained) if (ref) napi_delete_reference(env,ref);
        if (work) napi_delete_async_work(env,work);
    }
};

bool hold(Job & j,napi_value value,ink::Bytes & data,size_t n,int index) {
    void * buffer=nullptr;
    if (napi_get_arraybuffer_info(j.env,value,&buffer,&data.count)!=napi_ok ||
        data.count!=n || !buffer || napi_create_reference(j.env,value,1,&j.retained[index])!=napi_ok) return false;
    data.p=static_cast<const unsigned char*>(buffer);
    return true;
}
void execute(napi_env,void * opaque) noexcept {
    auto & j=*static_cast<Job*>(opaque);
    try {
        j.results=ink::recognize(j.token,j.pixels,j.w,j.h,j.models);
    } catch (...) {
        j.failed=true;
    }
}
bool number(napi_env env,napi_value dst,const char * field,int val) {
    napi_value n{};
    return napi_create_int32(env,val,&n)==napi_ok && napi_set_named_property(env,dst,field,n)==napi_ok;
}
bool array(napi_env env,const Job & j,napi_value & rows) {
    if (napi_create_array_with_length(env,j.results.size(),&rows)!=napi_ok) return false;
    uint32_t i=0;
    for(const auto & row:j.results){
        napi_value item{},text{};
        if(napi_create_object(env,&item)!=napi_ok ||
           napi_create_string_utf8(env,row.text.data(),row.text.size(),&text)!=napi_ok ||
           napi_set_named_property(env,item,"value",text)!=napi_ok ||
           !number(env,item,"x",row.x) || !number(env,item,"y",row.y) ||
           !number(env,item,"width",row.width) || !number(env,item,"height",row.height) ||
           napi_set_element(env,rows,i++,item)!=napi_ok) return false;
    }
    return true;
}
void finish(napi_env env,napi_status status,void * opaque) {
    std::unique_ptr<Job> j(static_cast<Job*>(opaque));
    if (!env) {j->env=nullptr;return;}
    napi_value result{};
    if (status==napi_ok && !j->failed && j->token==ink::ticket() && array(env,*j,result)) {
        napi_resolve_deferred(env,j->done,result);
    } else {
        napi_value message{};
        napi_create_string_utf8(env,"localOCR",NAPI_AUTO_LENGTH,&message);
        napi_create_error(env,nullptr,message,&result);
        napi_reject_deferred(env,j->done,result);
    }
}
napi_value fail(napi_env env) {
    napi_throw_error(env,nullptr,"localOCR");
    return nullptr;
}
napi_value scan(napi_env env,napi_callback_info info) {
    try {
        auto j=std::make_unique<Job>();
        j->env=env;
        napi_value args[9]{}, name{}, promise{};
        size_t argc=9;
        if (napi_get_cb_info(env,info,&argc,args,nullptr,nullptr)!=napi_ok || argc!=9 ||
            napi_get_value_int32(env,args[1],&j->w)!=napi_ok || napi_get_value_int32(env,args[2],&j->h)!=napi_ok ||
            j->w<48 || j->h<48 || j->w>2500 || j->h>2500 || j->w*j->h>3100000 ||
            !hold(*j,args[0],j->pixels,size_t(j->w)*j->h*4,0) ||
            !hold(*j,args[3],j->models.detector,24821,1) || !hold(*j,args[4],j->models.detWeights,2357216,2) ||
            !hold(*j,args[5],j->models.reader,20031,3) || !hold(*j,args[6],j->models.recWeights,8242276,4) ||
            !hold(*j,args[7],j->models.korean,19356,5) || !hold(*j,args[8],j->models.koWeights,6684280,6))
            return fail(env);
        j->token=ink::ticket();
        if (napi_create_string_utf8(env,"NHLocalOCR",NAPI_AUTO_LENGTH,&name)!=napi_ok ||
            napi_create_promise(env,&j->done,&promise)!=napi_ok ||
            napi_create_async_work(env,nullptr,name,execute,finish,j.get(),&j->work)!=napi_ok ||
            napi_queue_async_work(env,j->work)!=napi_ok) return fail(env);
        j.release();
        return promise;
    }catch(...){return fail(env);}
}
napi_value cancel(napi_env env,napi_callback_info) {
    ink::cancel();
    napi_value result{};
    napi_get_undefined(env,&result);
    return result;
}
napi_value init(napi_env env,napi_value exports) {
    const napi_property_descriptor spec[]={
        {"scan",nullptr,scan,nullptr,nullptr,nullptr,napi_default,nullptr},
        {"cancel",nullptr,cancel,nullptr,nullptr,nullptr,napi_default,nullptr}
    };
    return napi_define_properties(env,exports,2,spec)==napi_ok ? exports:fail(env);
}
}
NAPI_MODULE(nhocr,init)
