using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    // The route points toward the street. Leaving the platform is free. An
    // in-game travel card operates the adjacent inward lane on the way back.
    public sealed class StationAccess : MonoBehaviour
    {
        public Transform boothSign, entrySign, exitSign, reader, entryArm, exitArm, accepted, card;
        public BoxCollider barrier, exitStop;
        private float clock;
        private float grantedUntil, exitUntil, opening, leaving;
        private bool passed;

        private void Awake()
        {
            Letter(boothSign,"Güvenlik",1.06f,.19f);
            Letter(entrySign,"Giriş",.72f,.20f);
            Letter(exitSign,"Çıkış",.83f,.20f);
            if(accepted) accepted.gameObject.SetActive(false);
            if(card) card.gameObject.SetActive(false);
        }

        private static void Letter(Transform face,string words,float width,float height)
        {
            MuseumPlate.Write(face,words,new Vector2(width,height));
            var label=face.GetComponentInChildren<Text>();
            if(label)label.color=Color.white;
        }

        public bool CanTap(Vector3 feet)
        {
            if(!reader || opening>.02f || grantedUntil>clock)return false;
            var relative=feet-reader.position;
            float approach=Vector3.Dot(relative,transform.forward);
            return approach>-.25f && approach<1.45f && Mathf.Abs(Vector3.Dot(relative,transform.right))<1.02f &&
                   Mathf.Abs(relative.y+1.08f)<.85f;
        }

        public bool Tap(Vector3 feet)
        {
            if(!CanTap(feet))return false;
            grantedUntil=clock+3.6f;
            passed=false;
            MuseumSound.Play(Cue.Confirm,.8f);
            MuseumSound.Haptic(0);
            return true;
        }

        public void Step(Vector3 feet,float dt)
        {
            clock+=dt;
            float now=clock;
            float depth=Vector3.Dot(feet-transform.position,transform.forward);
            float across=Mathf.Abs(Vector3.Dot(feet-transform.position,transform.right));
            bool near=across<2.5f && Mathf.Abs(feet.y-transform.position.y)<1.25f;
            if(near && depth> -2.8f && depth<.12f)exitUntil=now+1f;
            if(near && depth<-.6f && grantedUntil>now)passed=true;
            bool occupied=near && Mathf.Abs(depth)<.72f;
            bool paid=grantedUntil>now && !passed;
            bool entry=paid || (opening>.8f && occupied);
            bool exit=exitUntil>now || (leaving>.8f && occupied);
            float prev=opening,old=leaving;
            opening=Mathf.MoveTowards(opening,entry?1:0,dt*3.4f);
            leaving=Mathf.MoveTowards(leaving,exit?1:0,dt*2.8f);
            float angle=entryArm.localPosition.x<0?-87f:87f;
            if(prev!=opening)entryArm.localRotation=Quaternion.Euler(0,angle*Mathf.SmoothStep(0,1,opening),0);
            if(old!=leaving)exitArm.localRotation=Quaternion.Euler(0,angle*Mathf.SmoothStep(0,1,leaving),0);
            // The public exit swings away from arriving passengers. Leave it
            // passable in both directions until the last passenger clears it.
            if (exitStop) exitStop.enabled=near && !exit && depth>.20f && depth<5.2f && leaving<.12f;
            if(barrier.enabled!=(opening<.81f))barrier.enabled=opening<.81f;
            if(accepted.gameObject.activeSelf!=entry)accepted.gameObject.SetActive(entry);
            float age=now-(grantedUntil-3.6f);
            bool showing=paid && age<.82f;
            if(card.gameObject.activeSelf!=showing)card.gameObject.SetActive(showing);
            if(showing)
            {
                float rise=Mathf.SmoothStep(0,1,Mathf.Clamp01(age/.2f))*Mathf.SmoothStep(0,1,Mathf.Clamp01((.82f-age)/.26f));
                card.localPosition=new Vector3(0,-.17f,.24f)*(1-rise)+Vector3.forward*.078f;
            }
        }
    }
}
