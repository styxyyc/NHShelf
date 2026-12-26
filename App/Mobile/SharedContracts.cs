namespace NativeShelf.Bookshelf;

internal class Halt(string reason):Exception(reason);
internal record SelectionRule(string Group="",string Artist="",string Include="",string Exclude="",int Min=0,int Max=0,int Reading=0,bool Fresh=false,string Query="",int Language=0,int State=0,int Sort=0);
