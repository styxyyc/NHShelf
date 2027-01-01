using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Composition;

namespace Shelf;

// One compositor clock for all five slots. Dragging writes a displacement directly;
// the UI samples the settling curve only when another gesture takes over.
internal sealed class DeckMotion
{
    const float Duration=310,Decay=56;
    readonly CompositionPropertySet state;
    readonly ScalarKeyFrameAnimation elapsed;
    CompositionScopedBatch active;
    long started;
    double origin;
    internal bool Running=>active!=null;
    internal double Offset {
        get{
            if(!Running)return origin;
            var t=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return t>=Duration?0:origin*Math.Exp(-t/Decay);
        }
        set{
            if(Running){
                active=null;
                state.StopAnimation("Time");
                state.InsertScalar("Time",0);
            }
            origin=value;
            state.InsertScalar("Shift",(float)value);
        }
    }

    internal DeckMotion(Compositor compositor){
        state=compositor.CreatePropertySet();
        state.InsertScalar("Time",0);
        state.InsertScalar("Shift",0);
        state.InsertScalar("Gap",0);
        state.InsertScalar("Tilt",0);
        state.InsertVector3("Pivot",Vector3.Zero);
        state.InsertMatrix4x4("Perspective",Matrix4x4.Identity);
        elapsed=compositor.CreateScalarKeyFrameAnimation();
        elapsed.InsertKeyFrame(0,0);
        elapsed.InsertKeyFrame(1,Duration,compositor.CreateLinearEasingFunction());
        elapsed.Duration=TimeSpan.FromMilliseconds(Duration);
    }
    internal void Connect(int slot,Visual face,Visual shade){
        state.InsertScalar("Lane"+slot,0);
        string x=$"(deck.Lane{slot}+deck.Shift*Pow(0.36787944,deck.Time/decay))";
        string side=$"Clamp(Abs({x}),0,1)";
        string scale=$"(1-0.15*{side})";
        void Bind(Visual visual,string property,string expression){
            var animation=state.Compositor.CreateExpressionAnimation(expression);
            animation.SetReferenceParameter("deck",state);
            animation.SetScalarParameter("decay",Decay);
            visual.StartAnimation(property,animation);
        }
        Bind(face,"TransformMatrix",
            "Matrix4x4.CreateTranslation(-deck.Pivot) * "+
            $"Matrix4x4.CreateScale(Vector3({scale},{scale},{scale})) * "+
            $"Matrix4x4.CreateFromAxisAngle(Vector3(0,1,0),-deck.Tilt*Clamp({x},-1,1)) * "+
            $"deck.Perspective * Matrix4x4.CreateTranslation(deck.Pivot+Vector3(deck.Gap*{x},0,0))");
        Bind(face,"Opacity",$"Clamp((1.65-Abs({x}))/0.65,0,1)");
        Bind(shade,"Opacity",$"0.24*{side}");
        Bind(face,"Translation",$"Vector3(0,0,28-18*{side})");
    }
    internal void Size(double width,double height,double gap,double angle){
        state.InsertVector3("Pivot",new((float)width/2,(float)height/2,0));
        var projection=Matrix4x4.Identity;
        projection.M34=-1f/(float)(height*3.2);
        state.InsertMatrix4x4("Perspective",projection);
        state.InsertScalar("Gap",(float)gap);
        state.InsertScalar("Tilt",(float)(angle*Math.PI/180));
    }
    internal void Position(int index){
        for(int d=-2;d<=2;d++)state.InsertScalar("Lane"+((index+d+5)%5),d);
    }
    internal double TakeOver(){
        var value=Offset;
        Offset=value;
        return value;
    }
    internal void Settle(){
        var batch=active=state.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        started=Stopwatch.GetTimestamp();
        state.StartAnimation("Time",elapsed);
        batch.Completed+=(sender,_)=>{if(ReferenceEquals(active,sender))Offset=0;};
        batch.End();
    }
}
