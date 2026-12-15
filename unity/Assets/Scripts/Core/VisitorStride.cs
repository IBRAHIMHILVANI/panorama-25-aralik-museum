using UnityEngine;

namespace AntepMuseum
{
    public sealed partial class VisitorGrounding
    {
        private VisitorWalk driver;
        private Animator actor;
        private Transform skull, neck, chest, upperL, lowerL, handL, upperR, lowerR, handR;
        private float strideWeight, leftTip, rightTip, filteredPace;
        private Vector3 travelAxis;
        private float brakeWindow;
        private bool collecting, plantLeft;
        private static readonly int Moving = Animator.StringToHash(VisitorMotion.Locomotion);

        private void BindStride(Animator rig)
        {
            actor=rig;
            driver=rig.GetComponent<VisitorWalk>();
            skull=rig.GetBoneTransform(HumanBodyBones.Head);
            neck=rig.GetBoneTransform(HumanBodyBones.Neck);
            chest=rig.GetBoneTransform(HumanBodyBones.Spine);
            upperL=rig.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            lowerL=rig.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            handL=rig.GetBoneTransform(HumanBodyBones.LeftHand);
            upperR=rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
            lowerR=rig.GetBoneTransform(HumanBodyBones.RightLowerArm);
            handR=rig.GetBoneTransform(HumanBodyBones.RightHand);
        }

        // Counter_Idle_Loop is a weight-on-one-leg pose. Keep its breathing
        // and relative head turn, remove its persistent sideways bend. Save the
        // ankles in Apply first so neither boot follows the pelvis correction.
        private bool Balance(Transform figure,bool probe)
        {
            if(!driver || !actor || !neck || !upperL || !upperR || !chest || !driver.CanBalance) return false;
            var state=actor.GetCurrentAnimatorStateInfo(0);
            bool Rest(AnimatorStateInfo clip) => clip.shortNameHash==Moving || clip.IsName(VisitorMotion.IdleLook) || clip.IsName(VisitorMotion.Talk);
            float alpha=Rest(state)?1f:0f;
            if(actor.IsInTransition(0))
            {
                var next=actor.GetNextAnimatorStateInfo(0);
                float to=Rest(next)?1f:0f;
                alpha=Mathf.Lerp(alpha,to,actor.GetAnimatorTransitionInfo(0).normalizedTime);
            }
            alpha*=1-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.01f,.86f,actor.GetFloat(VisitorMotion.Speed)));
            if(alpha<.001f)return false;
            Vector3 right=figure.right, forward=figure.forward;
            float Side(Vector3 delta)=>Mathf.Atan2(Vector3.Dot(delta,right),delta.y)*Mathf.Rad2Deg;
            // Keep the gaze already solved by the animator. The chest adjustment
            // must not tip the head or carry the relaxed hands off to one side.
            Quaternion headWorld=skull ? skull.rotation : Quaternion.identity;
            Quaternion armL=upperL.rotation,armR=upperR.rotation;
            Vector3 waist=hips.position;
            Vector3 hipLine=rightThigh.position-leftThigh.position;
            float pelvisAngle=-Mathf.Atan2(hipLine.y,Vector3.Dot(hipLine,right))*Mathf.Rad2Deg;
            hips.rotation=Quaternion.AngleAxis(Mathf.Clamp(pelvisAngle,-8,8)*alpha,forward)*hips.rotation;
            float correction=Side(neck.position-waist);
            chest.rotation=Quaternion.AngleAxis(Mathf.Clamp(correction*1.28f,-13f,13f)*alpha,forward)*chest.rotation;
            Vector3 shoulderLine=upperR.position-upperL.position;
            float offset=Mathf.Clamp(shoulderLine.y*.5f,-.036f,.036f)*alpha;
            if(upperL.parent!=upperR.parent && upperL.parent!=chest && upperR.parent!=chest)
            {
                void Level(Transform arm,float height)
                {
                    Transform collar=arm.parent;
                    Quaternion keep=arm.rotation;
                    Vector3 across=arm.position-collar.position;
                    collar.rotation=Quaternion.FromToRotation(across,across+Vector3.up*height)*collar.rotation;
                    arm.rotation=keep;
                }
                Level(upperL,offset);
                Level(upperR,-offset);
            }
            upperL.rotation=armL; upperR.rotation=armR;
            if (skull)
            {
                float offsetAngle=Side(skull.position-neck.position);
                neck.rotation=Quaternion.AngleAxis(Mathf.Clamp(offsetAngle,-16,16)*alpha,forward)*neck.rotation;
                skull.rotation=headWorld;
            }
            return true;
        }

        // The animation supplies the turning pelvis, shoulders and head. Place the
        // soles in travel space, then solve the legs once, together with the floor.
        // The arc shortens for a light stick push and becomes a run at full extension.
        private void PlanStride(Transform figure,bool probe,float dt,ref Vector3 a,ref Vector3 b,ref Quaternion qa,ref Quaternion qb)
        {
            leftTip=rightTip=0;
            if(!probe || !actor || !driver || !leftToe || !rightToe) {strideWeight=0;return;}
            var state=actor.GetCurrentAnimatorStateInfo(0);
            if(actor.IsInTransition(0) && actor.GetNextAnimatorStateInfo(0).shortNameHash==Moving)
                state=actor.GetNextAnimatorStateInfo(0);
            float measured=driver.TravelSpeed;
            if(state.shortNameHash!=Moving){strideWeight=filteredPace=0;return;}
            filteredPace=Damped.Toward(filteredPace,measured,.048f,dt);
            float speed=filteredPace;
            float share=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.025f,.68f,measured));
            // Wait for the jog blend to return to neutral under the procedural
            // stance. Otherwise the old trailing leg swings through the stance.
            if(strideWeight>.78f && actor.GetFloat(VisitorMotion.Speed)>.045f)share=1;
            strideWeight=Mathf.MoveTowards(strideWeight,share,dt*(share>strideWeight?10f:5.4f));
            if(strideWeight<.001f)return;
            Vector3 axis=Vector3.ProjectOnPlane(driver.TravelVelocity,Vector3.up).normalized;
            if(axis.sqrMagnitude<.5f)axis=figure.forward;
            travelAxis = !placed || travelAxis.sqrMagnitude<.5f || Vector3.Dot(travelAxis,axis)<0f ?
                axis : Vector3.Slerp(travelAxis,axis,Damped.Share(.044f,dt));
            float run=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.84f,3.48f,speed));
            float phase=Mathf.Repeat(state.normalizedTime-.078f,1f);
            float angle=phase*2f*Mathf.PI;
            float moving=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.07f,1.03f,speed));
            float period=VisitorWalk.Cycle(speed/stature);
            float span=Mathf.Min(speed*period,2.84f);
            float wave=Mathf.Cos(2*angle);
            float y=Mathf.Lerp(.937f-.017f*wave,.903f-.028f*Mathf.Cos(2*angle-1.46f),run);
            Vector3 middle = figure.position + stature*(Vector3.up*y + figure.forward*.012f -
                figure.right*(Mathf.Sin(angle)*Mathf.Lerp(.018f,.011f,run)));
            // The imported idle has a 25 cm forward root offset. Match it during the final collecting step.
            var rest=figure.position+stature*(figure.forward*.246f+Vector3.up*.969f);
            hips.position=Vector3.Lerp(hips.position,Vector3.Lerp(rest,middle,moving),strideWeight);
            if(chest)
                chest.rotation=Quaternion.AngleAxis(Mathf.Lerp(4.5f,6.5f,run)*strideWeight,figure.right)*chest.rotation;
            Arm(upperL,lowerL,handL,figure,-1,angle,run,moving);
            Arm(upperR,lowerR,handR,figure,1,angle,run,moving);
            leftTip=StepArc(figure,-1,phase,run,span,leftFoot,leftToe,ref a,ref qa);
            rightTip=StepArc(figure,1,Mathf.Repeat(phase+.5f,1),run,span,rightFoot,rightToe,ref b,ref qb);
            // A runner decelerating into idle has to put the leading heel down
            // before the other foot catches up. Never lift both shoes in the blend.
            if(measured>3.12f) {brakeWindow=.44f;collecting=false;}
            else if(brakeWindow>0)
            {
                brakeWindow-=dt;
                if(!collecting && measured<2.9f && measured<speed-.18f)
                {
                    collecting=true;
                    plantLeft=Vector3.Dot(a-b,travelAxis)>0;
                }
                if(collecting)
                {
                    float contact=Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.9f,1.92f,measured))*
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.093f,brakeWindow));
                    if(plantLeft)SetDown(figure,leftFoot,leftToe,leftThigh,contact,ref a,ref qa,ref leftTip);
                    else SetDown(figure,rightFoot,rightToe,rightThigh,contact,ref b,ref qb,ref rightTip);
                }
            }
        }

        private void SetDown(Transform body,Transform foot,Transform toe,Transform thigh,float blend,
            ref Vector3 at,ref Quaternion rotation,ref float toeHeight)
        {
            if(blend<=0)return;
            Vector3 tip=rotation*Quaternion.Inverse(foot.rotation)*(toe.position-foot.position);
            Vector3 flat=Quaternion.AngleAxis(40f,body.right)*body.forward;
            rotation=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(tip,flat),blend)*rotation;
            // Land where the decelerating root will stop. Keep this point
            // continuous with the neutral pose after the contact is released.
            Vector3 home=body.position + body.right*(plantLeft?-.148f:.148f)*stature
                +body.forward*(plantLeft?.15f:.32f)*stature + driver.TravelVelocity*.053f;
            Vector3 reach=Vector3.ProjectOnPlane(home-at,Vector3.up);
            at+=Vector3.ClampMagnitude(reach,.24f)*blend;
            at.y=Mathf.Lerp(at.y,body.position.y+.145f*stature,blend);
            toeHeight=Mathf.Lerp(toeHeight,.044f,blend);
            float required=Vector3.Distance(thigh.position,at);
            float available=Vector3.Distance(thigh.position,foot.parent.position)+Vector3.Distance(foot.parent.position,foot.position);
            hips.position-=Vector3.up*Mathf.Clamp(required-available+.006f,0,.075f)*blend;
        }

        private void Arm(Transform upper,Transform lower,Transform hand,Transform figure,int side,float angle,float run,float moving)
        {
            if(!upper || !lower || !hand)return;
            float swing=side*Mathf.Cos(angle-.18f)*Mathf.Lerp(19f,35f,run);
            float back=Mathf.Lerp(-13f,-22f,run)+swing;
            float flex=Mathf.Lerp(44,82,run)+swing*.28f;
            Vector3 Dir(float deg,float spread) => figure.forward*Mathf.Sin(deg*Mathf.Deg2Rad)-
                Vector3.up*Mathf.Cos(deg*Mathf.Deg2Rad)+figure.right*(side*spread);
            float mix=strideWeight*.83f*moving;
            var q=Quaternion.FromToRotation(lower.position-upper.position,Dir(back,.205f));
            upper.rotation=Quaternion.Slerp(Quaternion.identity,q,mix)*upper.rotation;
            q=Quaternion.FromToRotation(hand.position-lower.position,Dir(back+flex,-.058f));
            lower.rotation=Quaternion.Slerp(Quaternion.identity,q,mix)*lower.rotation;
        }

        private float StepArc(Transform body,int side,float phase,float run,float span,Transform ankle,Transform toe,
            ref Vector3 target, ref Quaternion turn)
        {
            float stance=Mathf.Lerp(.494f,.264f,run);
            float size=stature;
            // The ankle is behind the centre of the shoe. Release the heel
            // before lifting the toe, and land with the forefoot slightly raised.
            float start=Mathf.Min(.313f*size,span*stance*.425f);
            float z=start-span*phase;
            float toeOff=Mathf.SmoothStep(0,1,Mathf.InverseLerp(stance*.68f,stance,phase));
            float heelStrike=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.082f,phase));
            float lift=.142f+toeOff*.086f+heelStrike*.014f;
            float pitch=26*toeOff-10*heelStrike;
            float s=Mathf.InverseLerp(stance,1,phase);
            if(phase>stance)
            {
                // Hermite with the same horizontal velocity on either side of contact.
                float u=s*s*(3-2*s);
                z=start-span*phase+span*u;
                float flight=Mathf.Sin(Mathf.PI*s);
                lift=.142f+Mathf.Lerp(.086f,.014f,u)+Mathf.Lerp(.066f,.223f,run)*flight*flight;
                pitch=Mathf.Lerp(26f,-10f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.18f,.89f,s)))+
                    Mathf.Lerp(5f,22f,run)*Mathf.Sin(Mathf.PI*Mathf.Min(1,2*s));
            }
            Vector3 right=body.right;
            float reach=Mathf.Clamp(z,-.49f*size,.41f*size);
            Vector3 local=right*(side*size*Mathf.Lerp(.086f,.073f,run))+travelAxis*reach;
            // A sidestep may pass in front of the support foot but not through it.
            float width=Vector3.Dot(local,right)*side;
            if(width<.049f*size)local+=right*(side*(.049f*size-width));
            Vector3 dest=body.position+local+Vector3.up*(lift*size);
            float move=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.13f,1.19f,filteredPace));
            float resting=side<0?.15f:.32f;
            Vector3 neutral=body.position+size*(right*(side*.148f)+body.forward*resting+Vector3.up*(side<0?.144f:.152f));
            dest=Vector3.Lerp(neutral,dest,move);
            dest.y+=size*.049f*Mathf.Sin(Mathf.PI*move);
            target=Vector3.Lerp(target,dest,strideWeight);
            pitch*=move;
            Vector3 current=toe.position-ankle.position;
            var direction=Quaternion.AngleAxis(40f+pitch,right)*body.forward;
            Quaternion level=Quaternion.FromToRotation(current,direction);
            turn=Quaternion.Slerp(Quaternion.identity,level,strideWeight)*turn;
            return (target.y-body.position.y+(Quaternion.Slerp(Quaternion.identity,level,strideWeight)*current).y)/size;
        }
    }
}
